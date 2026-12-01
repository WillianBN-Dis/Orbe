using Agenda.Core;
using static Agenda.App.OrbeUi;

namespace Agenda.App;

internal sealed record ClientSummary(string Id,string Name,string? Phone);
internal sealed record ClientCardDetails(string Id,string Name,string? Phone,string? Workplace,string? Observations,bool Archived,Guid Version,string? ClientId=null);
internal sealed record ClientCardHistory(string Id,DateTimeOffset Start,string Title,string Status);
internal sealed record ClientContact(string Name,string? Phone);
internal sealed record ClientDirectoryEntry(string Name,string? PhoneEnding);
internal sealed record ClientCardView(ClientCardDetails Card,ClientCardHistory[] History,ClientContact? AccountContact=null);

internal static class ClientPages
{
 internal static Page List(CloudApi api,string? employeeId,Action<ClientCardDetails>? select=null)
 {
  var page=new CloudFormPage(api,select is null?"Clientes":"Selecionar cliente");
  page.ReloadOnReturn=true;
  var term=Input("Buscar nome ou telefone");
  var archived=new Switch();
  var list=Stack(10);
  var scope=employeeId is null?"":"&employeeId="+Uri.EscapeDataString(employeeId);
  async Task Refresh()
  {
   var items=await api.Get<ClientSummary[]>("team/clients?q="+Uri.EscapeDataString(term.Text??"")+scope+"&archived="+(select is null&&archived.IsToggled));
   list.Children.Clear();
   foreach(var item in items)
   {
    list.Add(Card(Stack(8,Text(item.Name,17,Ink,true),Text(item.Phone??"",14,Muted),Button(select is null?"Abrir ficha":"Selecionar",async()=>{
     if(select is null)
      await page.Navigation.PushAsync(Edit(api,employeeId,item.Id),false);
     else await page.Run(async()=>{
      var record=await api.Get<ClientCardView>("team/clients/"+Uri.EscapeDataString(item.Id));
      select(record.Card);
      await page.Navigation.PopAsync(false);
     });
    }))));
   }
   if(items.Length==0)list.Add(Text("Nenhuma ficha encontrada.",14,Muted));
  }
  page.Load=async()=>{
   page.Fields.Children.Clear();
   page.Fields.Add(Field("Nome ou telefone",term));
   if(select is null)
   {
    page.Fields.Add(Field("Mostrar fichas arquivadas",archived));
    page.Fields.Add(Button("Nova ficha",async()=>await page.Navigation.PushAsync(Edit(api,employeeId,null),false)));
    page.Fields.Add(Button("Buscar clientes da empresa",async()=>await page.Navigation.PushAsync(Directory(api),false),quiet:true));
   }
   page.Fields.Add(Button("Buscar",()=>page.Run(Refresh),primary:true));
   page.Fields.Add(list);
   await Refresh();
  };
  return page;
 }

 private static Page Directory(CloudApi api)
 {
  var page=new CloudFormPage(api,"Clientes da empresa");
  var term=Input("Digite pelo menos dois caracteres");term.MaxLength=150;
  var list=Stack(10);
  page.Fields.Add(Field("Nome ou final do telefone",term));
  page.Fields.Add(Button("Buscar na empresa",()=>page.Run(async()=>{
   var text=term.Text?.Trim()??"";
   if(text.Length<2)throw new ArgumentException("Digite pelo menos dois caracteres para buscar.");
   var rows=await api.Get<ClientDirectoryEntry[]>("team/client-directory?q="+Uri.EscapeDataString(text));
   list.Children.Clear();
   foreach(var item in rows)
   {
    var content=Stack(6,Text(item.Name,17,Ink,true));
    if(item.PhoneEnding is {} phone)content.Add(Text("Telefone final "+phone,14,Muted));
    list.Add(Card(content));
   }
   if(rows.Length==0)list.Add(Text("Nenhuma cliente encontrada.",14,Muted));
  }),primary:true));
  page.Fields.Add(list);
  return page;
 }

 internal static Page Edit(CloudApi api,string? employeeId,string? id)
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
    var payload=new{employeeId,name=name.Text,phone=phone.Text,workplace=workplace.Text,observations=notes.Text,version=card?.Version,archived=archived.IsToggled};
    if(id is null)await api.Post<ClientCardDetails>("team/clients",payload);
    else await api.Put<ClientCardDetails>("team/clients/"+Uri.EscapeDataString(id),payload);
    await page.Navigation.PopAsync(false);
   });
  };
  return page;
 }
}
