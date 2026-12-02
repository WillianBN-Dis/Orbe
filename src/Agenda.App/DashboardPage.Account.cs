using Agenda.Core;
using static Agenda.App.OrbeUi;

namespace Agenda.App;
public sealed partial class DashboardPage
{
 private void RenderAccount()
 {
  var current=repository?.EmployeeId;
  var scope=Stack(10);
  if(profile.Owner&&repository is not null)
  {
   var choices=new[]{"Visão geral · todos os profissionais"}.Concat(people.Select(x=>x.Caption)).ToArray();var picker=new Picker{ItemsSource=choices,SelectedIndex=current is null?0:Array.FindIndex(people,x=>x.Id==current)+1};
   picker.SelectedIndexChanged+=async(_,_)=>await Guard(async()=>{var previous=repository.EmployeeId;repository.EmployeeId=picker.SelectedIndex<=0?null:people[picker.SelectedIndex-1].Id;try{await Reload();}catch{repository.EmployeeId=previous;throw;}Preferences.Default.Set("orbe-employee-id",repository.EmployeeId??"");BuildShell();});scope.Add(Field("Profissional",picker));
  }
  else scope.Add(Text(people.FirstOrDefault(x=>x.Id==profile.EmployeeId)?.DisplayName??profile.FullName,14,Muted));
  var email=Text(profile.Email,13,Muted);email.LineBreakMode=LineBreakMode.CharacterWrap;
  var personal=AccountSection("Perfil","people",Stack(9,Text(profile.FullName,23,Ink,true),email,Pill(profile.Owner?"Administrador":"Profissional",Violet)));
  var planStatus=Text("",13,Muted);planStatus.IsVisible=false;
  personal.Add(planStatus);
  _=RefreshPlanStatus(planStatus);
  personal.Add(AccountAction("Editar meu cadastro","people",async()=>await Navigation.PushAsync(AccountPages.Profile(client,profile),false)));
  personal.Add(AccountAction("Abrir meu espaço no site","link",()=>Guard(async()=>await Launcher.Default.OpenAsync(new Uri(AppEnvironment.PortalUrl+"/equipe")))));

  var workspace=AccountSection("Agenda em foco","calendar",scope);
  workspace.Add(AccountAction("Trocar empresa","people",()=>Guard(async()=>{
   var businesses=await client.Get<BusinessChoice[]>("businesses/mine");
   if(businesses.Length==0){await DisplayAlertAsync("Empresas","Nenhum vínculo está ativo.","Entendi");return;}
   var names=businesses.Select(x=>x.Name+" · "+x.Slug).ToArray();
   var chosen=await DisplayActionSheetAsync("Selecione a empresa","Cancelar",null,names);
   var index=Array.IndexOf(names,chosen);
   if(index<0)return;
   await SwitchCompany(businesses[index].Slug);
  })));
  workspace.Add(AccountAction("Jornadas, folgas e compromissos","clock",async()=>await Navigation.PushAsync(AccountPages.Hours(client,profile,current),false)));
  workspace.Add(AccountAction("Reservas online","link",async()=>{
   if(profile.Owner&&current is null){await DisplayAlertAsync("Reservas online","Selecione um profissional em Agenda em foco.","OK");return;}
   await Navigation.PushAsync(AccountPages.OnlineBooking(client,current),false);
  }));
  workspace.Add(AccountAction("Clientes","people",async()=>{
   if(profile.Owner&&current is null){await DisplayAlertAsync("Clientes","Selecione um profissional em Agenda em foco.","OK");return;}
   await Navigation.PushAsync(ClientPages.List(client,current,companyWorkspace:client.CompanyClientsAvailable,manageCompany:profile.Owner),false);
  }));
  if(profile.Owner&&client.CompanyClientsAvailable)
   workspace.Add(AccountAction("Clientes da empresa","people",()=>Navigation.PushAsync(ClientPages.Directory(client,current,canManage:true),false)));
  if(!profile.Owner)workspace.Add(AccountAction("Meus serviços","calendar",async()=>await Navigation.PushAsync(AccountPages.Services(client),false)));

  var account=Stack(18);
  account.MaximumWidthRequest=1240;account.HorizontalOptions=LayoutOptions.Fill;
  var heading=Text("Minha conta",compact?28:32,Ink,true);SemanticProperties.SetHeadingLevel(heading,SemanticHeadingLevel.Level1);
  account.Add(heading);
  var workCards=Stack(16,Card(workspace,compact?16:22));
  if(profile.Owner)
  {
   var management=AccountSection("Gestão da empresa","people",
    AccountAction("Equipe e acessos","people",async()=>await Navigation.PushAsync(AccountPages.Employees(client),false)),
    AccountAction("Serviços","calendar",async()=>await Navigation.PushAsync(AccountPages.Services(client),false)),
    AccountAction("Regras e reservas online","clock",async()=>await Navigation.PushAsync(AccountPages.Settings(client),false)),
    AccountAction("Importar e atribuir histórico","arrow",async()=>await Navigation.PushAsync(AccountPages.Import(client),false)));
   workCards.Add(Card(management,compact?16:22));
  }
  View? platformCard=null;
  if(profile.Owner&&(client.Business is null or "orbe"))
  {
   var platform=AccountSection("Administração do Orbe","people",
    AccountAction("Empresas","people",async()=>await Navigation.PushAsync(AccountPages.PlatformDirectory(client,slug=>Guard(()=>SwitchCompany(slug))),false)),
    AccountAction("Convites das empresas","link",async()=>await Navigation.PushAsync(AccountPages.PlatformInvitations(client),false)),
    AccountAction("Configurar conexão","refresh",async()=>await Navigation.PushAsync(AccountPages.Connection(client),false)));
   platformCard=Card(platform,compact?16:22);
  }
  var support=AccountSection("Ajuda e acesso","link",AccountAction("Suporte","link",()=>Guard(OpenSupport)),AccountAction("Atualizar dados","refresh",Refresh));
#if (ANDROID || WINDOWS) && !ORBE_TEST
  support.Add(AccountAction("Atualizar aplicativo","down",async()=>await Navigation.PushAsync(new UpdatePage(),false)));
#endif
  support.Add(Rule());
  support.Add(AccountAction("Sair da conta","arrow",async()=>{if(await DisplayAlertAsync("Sair da sua conta?","Você precisará entrar novamente para acessar sua agenda.","Sair","Manter")){appointments=[];entries=[];await CloudSessionStore.End(this,client);}},danger:true));
  var profileCard=Card(personal,compact?16:22);
  var supportCard=Card(support,compact?16:22);
  if(Wide)
  {
   var personalCards=Stack(16,profileCard,supportCard);
   if(platformCard is not null)personalCards.Add(platformCard);
   account.Add(Columns(true,personalCards,workCards,1,1.15,18));
  }
  else
  {
   account.Add(profileCard);account.Add(workCards);
   if(platformCard is not null)account.Add(platformCard);
   account.Add(supportCard);
  }
  account.Add(Row(8,spinner,status));
  account.Add(new BoxView{HeightRequest=18,Color=Colors.Transparent});
  body.Add(account);
 }
 private static VerticalStackLayout AccountSection(string title,string glyph,params View[] fields)
 {
  var label=Text(title,18,Ink,true);SemanticProperties.SetHeadingLevel(label,SemanticHeadingLevel.Level2);
  var icon=Card(Icon(glyph,Violet,18),9,Color.FromArgb("#28213F"),Colors.Transparent,10);
  return Stack(12,[Row(10,icon,label),..fields]);
 }
 private static Grid AccountAction(string title,string glyph,Func<Task> action,bool danger=false)
 {
  var button=Button(title,action,danger:danger);
  button.HorizontalOptions=LayoutOptions.Fill;button.MaximumWidthRequest=double.PositiveInfinity;
  button.MinimumHeightRequest=50;button.FontSize=13;button.Padding=new Thickness(42,12,42,12);
  var icon=Icon(glyph,danger?Coral:Muted,17);
  icon.HorizontalOptions=LayoutOptions.Start;icon.VerticalOptions=LayoutOptions.Center;icon.Margin=new Thickness(15,0,0,0);
  return new Grid{Children={button,icon}};
 }
 private async Task RefreshPlanStatus(Label label)
 {
  try
  {
   var plan=await client.Get<CloudWorkspaceAccess>("team/access");
   label.Text=plan.RenewalGraceUntil is {} grace?$"Renovação em atraso. Seu acesso continua até {client.Local(grace):dd/MM/yyyy}. Confira o e-mail da Kiwify.":
    plan.PaidUntil is {} paid&&plan.Paid?$"Acesso ativo até {client.Local(paid):dd/MM/yyyy}.":
    plan.Expired?"O acesso terminou. Você ainda pode consultar e ajustar os atendimentos já marcados.":
    plan.Complimentary?(plan.ComplimentaryActive?"Acesso profissional gratuito ativo.":"A concessão profissional foi encerrada."):
    plan.TrialUntil is {} trial?$"Teste grátis até {client.Local(trial):dd/MM/yyyy}.":"";
   label.IsVisible=label.Text.Length>0;
  }
  catch(CloudException){ }
 }
 private async Task SwitchCompany(string slug)
 {
  var next=new CloudApi(client.BaseUrl){AccessToken=client.AccessToken,Business=slug};
  CloudProfile account;
  try{account=await next.Me();}
  catch{next.Dispose();throw;}
  Preferences.Default.Set("orbe-business-"+account.Id,slug);
  client.Dispose();
  CloudSessionStore.Show(this,new DashboardPage(next,account));
 }
 private sealed record BusinessChoice(string Name,string Slug);
}
