#if DEBUG
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Agenda.Core;
namespace Agenda.App;
internal sealed class DebugNotificationFixture:HttpMessageHandler
{
 internal static CloudApi Api()=>new("http://localhost",new DebugNotificationFixture());
 private bool directoryCardCreated;
 private readonly ClientCardDetails[] companyCards=Enumerable.Range(1,32)
  .Select(i=>new ClientCardDetails($"directory-qa-{i}",$"Cliente de teste {i:D2}",(4800+i).ToString(),null,null,false,Guid.Empty)).ToArray();
 private static readonly ClientCardDetails[] cards=[
  new("card-qa-a","Cliente sintética A",null,null,"Observação da ficha A",false,Guid.Empty),
  new("card-qa-b","Cliente sintética B",null,null,"Observação da ficha B",false,Guid.Empty)
 ];
 private readonly List<CloudNotice> rows=Environment.GetEnvironmentVariable("ORBE_QA_PRICE_NOTICE")=="true"?[
 new(Guid.NewGuid(),"qa-price","Booking",DateTimeOffset.UtcNow.AddDays(2),DateTimeOffset.UtcNow,null,"Alisamento sintético","Profissional QA",PriceAdvice:true,StartingPriceCents:12500,ProfessionalName:"Profissional QA",ProfessionalPhone:"+5511900000001",TimeZoneId:"America/Sao_Paulo"),
 new(Guid.NewGuid(),"qa-no-phone","Booking",DateTimeOffset.UtcNow.AddDays(3),DateTimeOffset.UtcNow,null,"Flexível sem telefone","Profissional QA",PriceAdvice:true,StartingPriceCents:8000,ProfessionalName:"Profissional QA"),
 new(Guid.NewGuid(),"qa-fixed","Booking",DateTimeOffset.UtcNow.AddDays(4),DateTimeOffset.UtcNow,null,"Preço fixo","Profissional QA")
 ]:[new(Guid.NewGuid(),"qa-1","Booking",DateTimeOffset.UtcNow.AddDays(2),DateTimeOffset.UtcNow,null,"Atendimento de teste","Cliente sintética"),new(Guid.NewGuid(),"qa-2","Hour",DateTimeOffset.UtcNow.AddHours(1),DateTimeOffset.UtcNow,null,"Serviço de teste","Cliente sintética")];
 protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
 {
  if(request.RequestUri!.PathAndQuery=="/api/v1/team/services?employeeId=calendar-service-qa")
   return new HttpResponseMessage(HttpStatusCode.OK){Content=JsonContent.Create(new[]{
    new{id="service-qa",name="Serviço sintético do catálogo",durationMinutes=75,priceCents=4550,priceFrom=false,enabled=true},
    new{id="disabled-qa",name="Serviço desativado",durationMinutes=30,priceCents=2500,priceFrom=false,enabled=false}
   })};
  var path=request.RequestUri.AbsolutePath;
  if(path=="/api/v1/public/info"&&request.Method==HttpMethod.Get)
   return new HttpResponseMessage(HttpStatusCode.OK){Content=JsonContent.Create(new CloudInfo("Empresa de teste",false,"America/Sao_Paulo",24,false,true))};
  if(path=="/api/v1/team/client-directory"&&request.Method==HttpMethod.Get)
  {
   var directory=companyCards.Select((card,i)=>new ClientDirectoryEntry(card.Name,card.Phone,card.Id,
    $"Profissional de teste {i%2+1:D2}")).ToArray();
   var result=request.RequestUri.Query switch
   {
    "?offset=0&limit=31&q=4821&archived=False&includeCards=true"=>[directory[20]],
    "?offset=30&limit=31&q=&archived=False&includeCards=true"=>directory.Skip(30).ToArray(),
    "?offset=0&limit=31&q=&archived=True&includeCards=true"=>[new("Ficha arquivada de teste","4910")],
    "?offset=0&limit=31&q=&archived=False&includeCards=false"=>directory.Take(31)
     .Select(row=>new ClientDirectoryEntry(row.Name,row.PhoneEnding)).ToArray(),
    "?offset=0&limit=31&q=&archived=False&includeCards=true"=>directoryCardCreated
     ?[new("Cadastro sintético da empresa",null),..directory.Take(30)]:directory.Take(31).ToArray(),
    _=>Array.Empty<ClientDirectoryEntry>()
   };
   return new HttpResponseMessage(HttpStatusCode.OK){Content=JsonContent.Create(result)};
  }
  if(path=="/api/v1/team/employees"&&request.Method==HttpMethod.Get)
   return new HttpResponseMessage(HttpStatusCode.OK){Content=JsonContent.Create(new CloudEmployee[]{
    new("calendar-service-qa","Profissional de teste 01",true,Guid.Empty),new("team-service-qa","Profissional de teste 02",true,Guid.Empty),new("inactive-qa","Profissional inativo",false,Guid.Empty)
   })};
  if(path=="/api/v1/team/clients"&&request.Method==HttpMethod.Post)
  {
   using var body=JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
   var name=body.RootElement.GetProperty("name").GetString();
   var employee=body.RootElement.GetProperty("employeeId").GetString();
   directoryCardCreated=name=="Cadastro sintético da empresa"&&employee=="team-service-qa";
   return new HttpResponseMessage(directoryCardCreated?HttpStatusCode.OK:HttpStatusCode.BadRequest)
    {Content=JsonContent.Create(new ClientCardDetails("company-qa",name??"",null,null,null,false,Guid.Empty))};
  }
  if(path=="/api/v1/team/clients"&&request.Method==HttpMethod.Get)
   return new HttpResponseMessage(HttpStatusCode.OK){Content=JsonContent.Create(cards.Select(card=>new{card.Id,card.Name,card.Phone}))};
  if(path.StartsWith("/api/v1/team/clients/directory-qa-",StringComparison.Ordinal))
  {
   var index=Array.FindIndex(companyCards,card=>path.EndsWith("/"+card.Id,StringComparison.Ordinal));
   if(index<0)return new HttpResponseMessage(HttpStatusCode.NotFound);
   if(request.Method==HttpMethod.Get)
    return new HttpResponseMessage(HttpStatusCode.OK){Content=JsonContent.Create(new ClientCardView(companyCards[index],[]))};
   if(request.Method==HttpMethod.Put)
   {
    using var body=JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
    companyCards[index]=companyCards[index] with{Phone=body.RootElement.GetProperty("phone").GetString()};
    return new HttpResponseMessage(HttpStatusCode.OK){Content=JsonContent.Create(companyCards[index])};
   }
  }
  if(path.StartsWith("/api/v1/team/clients/",StringComparison.Ordinal)&&request.Method==HttpMethod.Get)
  {
   var card=cards.Single(item=>path.EndsWith("/"+item.Id,StringComparison.Ordinal));
   return new HttpResponseMessage(HttpStatusCode.OK){Content=JsonContent.Create(new ClientCardView(card,[]))};
  }
  if(path=="/api/v1/team/recurring"&&request.Method==HttpMethod.Post)
  {
   using var body=JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
   var valid=body.RootElement.GetProperty("clientCardId").GetString()=="card-qa-b"&&
    body.RootElement.GetProperty("notes").GetString()?.ReplaceLineEndings("\n")=="Observação da ficha B\n\nNota desta série";
   return new HttpResponseMessage(valid?HttpStatusCode.OK:HttpStatusCode.BadRequest){Content=JsonContent.Create(new{count=4,pending=0})};
  }
  if(path=="/api/v1/team/appointments"&&request.Method==HttpMethod.Post)
  {
   using var body=JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
   var input=body.RootElement;
   var serviceId=input.GetProperty("serviceId").GetString();
   var title=input.GetProperty("title").GetString();
   var correctService=title switch
   {
    "Serviço sintético do catálogo"=>serviceId=="service-qa"&&input.GetProperty("expectedCents").GetInt64()==4550&&
     input.GetProperty("clientCardId").GetString()=="card-qa-a"&&input.GetProperty("notes").GetString()?.ReplaceLineEndings("\n")=="Nota do atendimento\n\nObservação da ficha A\n\nComplemento A",
    "Serviço avulso sintético"=>serviceId is null,
    _=>false
   };
   var valid=input.GetProperty("employeeId").GetString()=="calendar-service-qa"&&input.GetProperty("priceFrom").GetBoolean()&&correctService;
   return new HttpResponseMessage(valid?HttpStatusCode.OK:HttpStatusCode.BadRequest){Content=JsonContent.Create(new{message=valid?"Salvo":"Confira o serviço e o recebimento manual."})};
  }
  if(request.Method==HttpMethod.Get&&(path is "/api/v1/team/appointments" or "/api/v1/team/entries" or "/api/v1/team/birthdays"))
   return new HttpResponseMessage(HttpStatusCode.OK){Content=JsonContent.Create(Array.Empty<object>())};
  var parts=request.RequestUri!.AbsolutePath.Split('/');if(parts.Length>4&&Guid.TryParse(parts[4],out var id)){
   var index=rows.FindIndex(x=>x.Id==id);if(index>=0){if(request.Method==HttpMethod.Delete)rows.RemoveAt(index);else rows[index]=rows[index] with{ReadAt=DateTimeOffset.UtcNow};}
   return new HttpResponseMessage(HttpStatusCode.NoContent);
  }
  return new HttpResponseMessage(HttpStatusCode.OK){Content=JsonContent.Create(new CloudInbox(rows.ToArray(),rows.Count(x=>x.ReadAt is null),rows.Count))};
 }
}
public sealed partial class DashboardPage
{
 internal async Task QaNotificationCheck(bool actions)
 {
  tab="Notificações";await LoadNotifications();
  if(Environment.GetEnvironmentVariable("ORBE_QA_PRICE_NOTICE")=="true"){
   if(inbox.Items.Length!=3||FindViews<Label>(this).Count(l=>l.Text?.Contains("entrará em contato com você para informar o valor final.")==true)!=2||FindViews<Button>(this).Count(b=>b.Text=="Falar com o profissional no WhatsApp")!=1)throw new Exception("Price advice/contact gating invalid");
#if WINDOWS
   await Task.Delay(300);if(Window?.Handler?.PlatformView is Microsoft.UI.Xaml.Window nativeWindow&&nativeWindow.Content is Microsoft.UI.Xaml.FrameworkElement root)await StartupCapture.Capture(root,Path.Combine(Path.GetTempPath(),$"orbe-price-notices-{Environment.ProcessId}.png"));
#endif
   File.WriteAllText(Path.Combine(Path.GetTempPath(),$"orbe-notifications-{Environment.ProcessId}.json"),System.Text.Json.JsonSerializer.Serialize(new{passed=true,priceAdvice=true}));return;
  }
  if(inbox.Items.Length!=2||inbox.UnreadCount!=2||!notificationBadges.Any(b=>b.IsVisible))throw new Exception("Unread badge/list missing");
  if(actions){await NoticeAction(inbox.Items[0],false);if(inbox.UnreadCount!=1)throw new Exception("Read count not updated");await NoticeAction(inbox.Items.Single(x=>x.ReadAt is null),true);if(inbox.UnreadCount!=0||inbox.Items.Length!=1||notificationBadges.Any(b=>b.IsVisible))throw new Exception("Delete/badge not updated");}
  System.IO.File.WriteAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(),$"orbe-notifications-{Environment.ProcessId}.json"),System.Text.Json.JsonSerializer.Serialize(new{passed=true,actions,unread=inbox.UnreadCount,items=inbox.Items.Length}));
 }
}
#endif
