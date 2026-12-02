using Agenda.Core;
using static Agenda.App.OrbeUi;

namespace Agenda.App;

internal sealed record ClientSummary(string Id,string Name,string? Phone);
internal sealed record ClientCardDetails(string Id,string Name,string? Phone,string? Workplace,string? Observations,bool Archived,Guid Version,string? ClientId=null);
internal sealed record ClientCardHistory(string Id,DateTimeOffset Start,string Title,string Status);
internal sealed record ClientContact(string Name,string? Phone);
internal sealed record ClientDirectoryEntry(string Name,string? PhoneEnding,string? CardId=null,string? ProfessionalName=null);
internal sealed record ClientCardView(ClientCardDetails Card,ClientCardHistory[] History,ClientContact? AccountContact=null);

internal static class ClientPages
{
 internal static Page List(CloudApi api,string? employeeId,Action<ClientCardDetails>? select=null,bool companyWorkspace=false,bool manageCompany=false)
 {
  var page=new CloudFormPage(api,select is null?"Clientes":"Selecionar cliente");
  page.ReloadOnReturn=true;
  var term=Input("Ex.: nome da cliente");term.MaxLength=150;
  var archived=new Switch();
  var list=Stack(10);
  var scope=employeeId is null?"":"&employeeId="+Uri.EscapeDataString(employeeId);
  async Task Refresh()
  {
   var items=await api.Get<ClientSummary[]>("team/clients?q="+Uri.EscapeDataString(term.Text??"")+scope+"&archived="+(select is null&&archived.IsToggled));
   list.Children.Clear();
   foreach(var item in items)
   {
    var contact=ContactSummary(item.Name,item.Phone);
    var action=Button(select is null?"Abrir ficha":"Selecionar",async()=>{
     if(select is null)
      await page.Navigation.PushAsync(Edit(api,employeeId,item.Id),false);
     else await page.Run(async()=>{
      var record=await api.Get<ClientCardView>("team/clients/"+Uri.EscapeDataString(item.Id));
      select(record.Card);
      await page.Navigation.PopAsync(false);
     });
    });
    list.Add(ContactCard(contact,action));
   }
   if(items.Length==0)list.Add(Text("Nenhuma ficha encontrada.",14,Muted));
  }
  var search=Stack(8,SearchField(term,"Nome ou telefone",()=>page.Run(Refresh)));
  if(select is null)search.Add(ArchiveFilter(archived,()=>page.Run(Refresh)));
  page.Fields.Spacing=14;
  page.Fields.Add(Card(search,14));
  if(select is null)
  {
   var newCard=Button("Nova ficha",async()=>await page.Navigation.PushAsync(Edit(api,employeeId,null),false));
   if(companyWorkspace)
   {
    var company=Button("Clientes da empresa",()=>SwitchClientList(page,Directory(api,employeeId,manageCompany)));
    page.Fields.Add(ClientActions(page,newCard,company));
   }
   else page.Fields.Add(newCard);
  }
  page.Fields.Add(list);
  page.Load=Refresh;
  return page;
 }

 private static View ClientActions(CloudFormPage page,Button newCard,Button otherList)
 {
  newCard.HorizontalOptions=otherList.HorizontalOptions=LayoutOptions.Fill;
  newCard.Padding=otherList.Padding=new Thickness(8,10);
  var actions=Columns(true,newCard,otherList,gap:8);
  actions.HorizontalOptions=LayoutOptions.Start;
  page.Fields.SizeChanged+=(_,_)=>actions.WidthRequest=Math.Clamp(page.Fields.Width,0,450);
  return actions;
 }

 private static async Task SwitchClientList(Page current,Page target)
 {
  var navigation=current.Navigation;
  navigation.InsertPageBefore(target,current);
  await navigation.PopAsync(false);
 }

 private static View ArchiveFilter(Switch archived,Func<Task> refresh)
 {
  const string label="Mostrar fichas arquivadas";
  var caption=Text(label,13,Muted);
  caption.VerticalOptions=LayoutOptions.Center;
  archived.MinimumHeightRequest=44;
  archived.OnColor=Violet;
  SemanticProperties.SetDescription(archived,label);
  archived.Toggled+=async(_,_)=>await refresh();
  return Between(caption,archived);
 }

 private static View SearchField(Entry term,string label,Func<Task> find)
 {
  var button=Button("Buscar",Search,primary:true);
  button.Padding=new Thickness(14,10);
  button.VerticalOptions=LayoutOptions.Fill;
  term.ReturnType=ReturnType.Search;
  term.Completed+=async(_,_)=>await Search();
  SemanticProperties.SetDescription(term,label);
  return Stack(6,Text(label,12,Muted,true),Between(Card(term,8,CanvasColor,Line,10),button));

  async Task Search(){term.Unfocus();await find();}
 }

 private static VerticalStackLayout ContactSummary(string name,string? contactDetail)
 {
  var content=Stack(4,Text(name,16,Ink,true));
  content.VerticalOptions=LayoutOptions.Center;
  if(!string.IsNullOrWhiteSpace(contactDetail))content.Add(Text(contactDetail,13,Muted));
  return content;
 }

 private static View ContactCard(View contact,Button? action)
 {
  if(action is null)return Card(contact,14);
  action.Padding=new Thickness(12,10);
  return Card(Between(contact,action),14);
 }

 internal static Page Directory(CloudApi api,string? employeeId,bool canManage)
 {
  const int pageSize=30;
  var page=new CloudFormPage(api,"Clientes da empresa"){ReloadOnReturn=true};
  var term=Input("Ex.: nome da cliente");term.MaxLength=150;
  var archived=new Switch();
  var list=Stack(10);
  var previousSearch="";
  var offset=0;
  var pagination=Stack(0);
  pagination.IsVisible=false;
  pagination.Add(Button("Carregar mais",()=>page.Run(()=>Refresh(previousSearch,append:true))));

  async Task Refresh(string text,bool append=false)
  {
   var start=append?offset:0;
   if(text.Length==1)throw new ArgumentException("Digite pelo menos dois caracteres para buscar.");
   var showArchived=archived.IsToggled;
   var includeCards=canManage?"true":"false";
   var rows=await api.Get<ClientDirectoryEntry[]>($"team/client-directory?offset={start}&limit={pageSize+1}&q={Uri.EscapeDataString(text)}&archived={showArchived}&includeCards={includeCards}");
   if(!append)
   {
    list.Children.Clear();
    previousSearch=text;
   }
   foreach(var item in rows.Take(pageSize))
   {
    var contact=ContactSummary(item.Name,item.PhoneEnding is {} phone?"Final do telefone · "+phone:null);
    if(item.ProfessionalName is {} professional)contact.Add(Text(professional,13,Muted));
    var open=canManage&&item.CardId is {} id?Button("Abrir ficha",()=>page.Navigation.PushAsync(Edit(api,null,id),false)):null;
    list.Add(ContactCard(contact,open));
   }
   if(!append&&rows.Length==0)list.Add(Text(showArchived?"Nenhuma ficha arquivada encontrada.":"Nenhuma ficha ativa encontrada.",14,Muted));
   offset=start+Math.Min(rows.Length,pageSize);
   pagination.IsVisible=rows.Length>pageSize;
  }

  var search=SearchField(term,"Nome ou final do telefone",()=>page.Run(()=>Refresh(term.Text?.Trim()??"")));
  var archiveFilter=ArchiveFilter(archived,()=>page.Run(async()=>{
   list.Children.Clear();
   pagination.IsVisible=false;
   await Refresh(previousSearch);
  }));
  page.Fields.Spacing=14;
  page.Fields.Add(Card(Stack(8,search,archiveFilter),14));
  var professionalList=Button("Clientes do profissional",()=>SwitchClientList(page,employeeId is null
   ?SelectProfessional(api,canManage):List(api,employeeId,companyWorkspace:true,manageCompany:canManage)));
  if(canManage)
  {
   var newCard=Button("Nova ficha",()=>page.Run(async()=>{
    var agendas=(await api.Get<CloudEmployee[]>("team/employees")).Where(item=>item.Enabled).ToArray();
    if(agendas.Length==0)throw new ArgumentException("Cadastre um profissional ativo na empresa para criar uma ficha.");
    await page.Navigation.PushAsync(Edit(api,employeeId,null,agendas),false);
   }));
   page.Fields.Add(ClientActions(page,newCard,professionalList));
  }
  else page.Fields.Add(professionalList);
  page.Fields.Add(list);
  page.Fields.Add(pagination);
  page.Load=()=>Refresh(previousSearch);
  return page;
 }

 private static Page SelectProfessional(CloudApi api,bool canManage)
 {
  var page=new CloudFormPage(api,"Clientes do profissional");
  var professional=new Picker{Title="Selecione o profissional",ItemDisplayBinding=new Binding(nameof(CloudEmployee.Caption))};
  page.Fields.Add(Field("Profissional",professional));
  page.Load=async()=>{
   var agendas=await api.Get<CloudEmployee[]>("team/employees");
   professional.ItemsSource=agendas;
   if(agendas.Length==0)throw new ArgumentException("Cadastre um profissional na empresa para consultar as fichas.");
   if(agendas.Length==1)professional.SelectedIndex=0;
  };
  page.SetActions("Ver fichas",()=>professional.SelectedItem is CloudEmployee employee
   ?SwitchClientList(page,List(api,employee.Id,companyWorkspace:true,manageCompany:canManage))
   :throw new ArgumentException("Selecione um profissional."));
  return page;
 }

 internal static Page Edit(CloudApi api,string? employeeId,string? id,CloudEmployee[]? agendas=null)
 {
  var page=new CloudFormPage(api,id is null?"Nova ficha":"Ficha da cliente");
  page.Load=async()=>{
   var details=id is null?null:await api.Get<ClientCardView>("team/clients/"+Uri.EscapeDataString(id));
   var card=details?.Card;
   var name=Input("Nome",card?.Name);name.MaxLength=150;
   var phone=Input("Telefone",card?.Phone);phone.MaxLength=40;phone.Keyboard=Keyboard.Telephone;
   var workplace=Input("Local de trabalho",card?.Workplace);workplace.MaxLength=150;
   var notes=new Editor{Text=card?.Observations,MaxLength=2000,MinimumHeightRequest=100,TextColor=Ink};
   var archived=new Switch{IsToggled=card?.Archived??false};
   Picker? professional=null;
   if(agendas is [var only])
    page.Fields.Add(Field("Profissional",Text(only.DisplayName,14,Ink)));
   else if(agendas is {Length:>1})
   {
    professional=new Picker{Title="Selecione o profissional",ItemsSource=agendas,ItemDisplayBinding=new Binding(nameof(CloudEmployee.DisplayName))};
    professional.SelectedIndex=Array.FindIndex(agendas,item=>item.Id==employeeId);
    page.Fields.Add(Field("Profissional",professional));
   }
   page.Fields.Add(Stack(14,Field("Nome",name),Field("Telefone · opcional",phone),Field("Local de trabalho · opcional",workplace),Field("Observações · opcional",notes,"Ao selecionar esta ficha, o Orbe preenche as observações do agendamento com este texto.")));
   if(details?.AccountContact is {} contact)
    page.Fields.Add(Button("Preencher contato da conta Orbe",()=>page.Run(async()=>{
     name.Text=contact.Name;phone.Text=contact.Phone;
     await page.DisplayAlertAsync("Contato preenchido","Confira os dados antes de salvar a ficha.","OK");
    }),quiet:true));
   if(card is not null)page.Fields.Add(Field("Arquivar ficha",archived,"A ficha sai da busca de clientes ativos. O histórico continua disponível."));
   if(card is {ClientId:null,Archived:false})
    page.Fields.Add(Button("Convidar cliente a vincular ficha",()=>page.Run(async()=>{
     var email=await page.DisplayPromptAsync("Vincular ficha","E-mail da conta Orbe da cliente",keyboard:Keyboard.Email);
     if(string.IsNullOrWhiteSpace(email))return;
     await api.Post<System.Text.Json.JsonElement>("team/clients/"+Uri.EscapeDataString(card.Id)+"/link",new{email});
     await page.DisplayAlertAsync("Vincular ficha","Se o e-mail corresponder a uma conta confirmada, a cliente receberá um link.","OK");
    })));
   if(details is not null)
   {
    page.Fields.Add(Text("Histórico de atendimentos",19,Ink,true));
    foreach(var item in details.History)
     page.Fields.Add(Text(api.Local(item.Start).ToString("dd/MM/yyyy HH:mm")+" · "+item.Title,14,Muted));
    if(details.History.Length==0)page.Fields.Add(Text("Nenhum atendimento registrado.",14,Muted));
   }
   page.SetActions("Salvar ficha",async()=>{
    if(card is {Archived:false}&&archived.IsToggled&&!await page.DisplayAlertAsync("Arquivar ficha?","O histórico será preservado. A ficha sairá da busca de clientes ativos.","Arquivar","Voltar"))return;
    var destination=employeeId;
    if(agendas is [var onlyAgenda])destination=onlyAgenda.Id;
    if(professional is not null)
     destination=(professional.SelectedItem as CloudEmployee)?.Id??throw new ArgumentException("Selecione o profissional da ficha.");
    var payload=new{employeeId=destination,name=name.Text,phone=phone.Text,workplace=workplace.Text,observations=notes.Text,version=card?.Version,archived=archived.IsToggled};
    if(id is null)await api.Post<ClientCardDetails>("team/clients",payload);
    else await api.Put<ClientCardDetails>("team/clients/"+Uri.EscapeDataString(id),payload);
    await page.Navigation.PopAsync(false);
   });
  };
  return page;
 }
}
