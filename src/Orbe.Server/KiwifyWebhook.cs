using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Orbe.Server;

internal static class KiwifyWebhook
{
 const int MaxBodyBytes=256*1024;

 internal static void MapKiwifyWebhook(this WebApplication app)
 {
  app.MapPost("/api/v1/webhooks/kiwify",Receive).AllowAnonymous();
 }

 internal static bool ConfiguredFor(IConfiguration config,string plan)=>
  config.GetValue<bool>("Kiwify:Enabled")&&
  (!string.IsNullOrWhiteSpace(config[$"Kiwify:Plans:{plan}:WebhookToken"])||
   !string.IsNullOrWhiteSpace(config["Kiwify:WebhookToken"]));

 private static async Task<IResult> Receive(HttpRequest request,IConfiguration config,OrbeDb db,TimeProvider clock,CancellationToken cancellation)
 {
  var token=config["Kiwify:WebhookToken"];
  var professionalToken=config["Kiwify:Plans:professional:WebhookToken"];
  var businessToken=config["Kiwify:Plans:business:WebhookToken"];
  if(!config.GetValue<bool>("Kiwify:Enabled")||
     (string.IsNullOrWhiteSpace(token)&&string.IsNullOrWhiteSpace(professionalToken)&&string.IsNullOrWhiteSpace(businessToken)))
   return Results.NotFound();
  var signatures=request.Query["signature"];
  if(signatures.Count!=1||signatures[0] is not {Length:40} signature||!signature.All(Uri.IsHexDigit))
   return Results.Unauthorized();
  if(!request.HasJsonContentType())return Results.StatusCode(415);
  if(request.ContentLength>MaxBodyBytes)return Results.StatusCode(413);
  var buffer=new byte[MaxBodyBytes+1];
  var length=await request.Body.ReadAtLeastAsync(buffer,buffer.Length,false,cancellation);
  if(length>MaxBodyBytes)return Results.StatusCode(413);
  var signatureBytes=Convert.FromHexString(signature);
  var sharedMatch=Matches(token,buffer,length,signatureBytes);
  var professionalMatch=Matches(professionalToken,buffer,length,signatureBytes);
  var businessMatch=Matches(businessToken,buffer,length,signatureBytes);
  if((sharedMatch?1:0)+(professionalMatch?1:0)+(businessMatch?1:0)!=1)return Results.Unauthorized();
  Guid? scopedProduct=null;
  if(professionalMatch||businessMatch)
  {
   scopedProduct=KiwifySubscriptions.ProductId(config,professionalMatch?"professional":"business");
   if(scopedProduct is null)return Results.NotFound();
  }

  JsonDocument document;
  try{document=JsonDocument.Parse(buffer.AsMemory(0,length));}
  catch(JsonException){return Results.BadRequest();}
  using(document)
  {
   var root=document.RootElement;
   if(root.ValueKind!=JsonValueKind.Object)return Results.BadRequest();
   var kind=Field(root,"webhook_event_type");
   if(kind is not ("order_approved" or "subscription_renewed" or "subscription_late" or "subscription_canceled" or "order_refunded" or "chargeback"))
    return Results.Ok();
   if(!Guid.TryParse(Field(root,"order_id"),out var order)||order==Guid.Empty||
      !Guid.TryParse(Field(root,"subscription_id"),out var subscription)||subscription==Guid.Empty)
    return Results.BadRequest();
   var details=Object(root,"Subscription");
   if(Field(details,"id") is {} nestedId&&(!Guid.TryParse(nestedId,out var nested)||nested!=subscription))
    return Results.BadRequest();
   var planId=Field(Object(details,"plan"),"id");
   var productField=Field(Object(root,"Product"),"product_id");
   Guid? productId=null;
   if(productField is not null)
   {
    if(!Guid.TryParse(productField,out var parsedProduct)||parsedProduct==Guid.Empty)return Results.BadRequest();
    productId=parsedProduct;
   }
   if(scopedProduct is {} expectedProduct)
   {
    if(productId is {} reportedProduct&&reportedProduct!=expectedProduct)return Results.Ok();
    // Initial approvals must identify the billed product explicitly.
    if(productId is null&&kind=="order_approved")return Results.BadRequest();
    productId=expectedProduct;
   }
   var paidUntilText=Field(Object(details,"customer_access"),"access_until");
   DateTimeOffset? accessUntil=null;
   if(DateTimeOffset.TryParse(paidUntilText,CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out var until))
    accessUntil=until.ToUniversalTime();
   var status=Field(root,"order_status");
   if(kind is "order_approved" or "subscription_renewed")
   {
    if(status!="paid"||accessUntil is null)return Results.BadRequest();
   }
   var receivedAt=clock.GetUtcNow();
   var buyerEmail=Field(Object(root,"Customer"),"email",254);
   var buyerKey=kind is "order_approved" or "subscription_renewed"?KiwifyRecovery.EmailKey(config,buyerEmail):null;
   await using var tx=await db.Database.BeginTransactionAsync(cancellation);
   await KiwifySubscriptions.LockSubscription(db,subscription,cancellation);
   var inserted=await db.Database.ExecuteSqlInterpolatedAsync($"""
    INSERT INTO "KiwifyWebhookEvents"
     ("OrderId","Kind","SubscriptionId","PlanId","ProductId","OrderStatus","AccessUntil","ReceivedAt","BuyerEmailKey")
    VALUES ({order},{kind},{subscription},{planId},{productId},{status},{accessUntil},{receivedAt},{buyerKey})
    ON CONFLICT ("OrderId","Kind") DO NOTHING
    """,cancellation);
   if(inserted!=0&&kind=="order_approved"&&productId is {} product&&
      Guid.TryParseExact(Field(Object(root,"TrackingParameters"),"s1"),"N",out var reference)&&
      buyerEmail is not null)
   {
    var email=buyerEmail.Trim().ToUpperInvariant();
    await KiwifySubscriptions.Bind(db,reference,subscription,product,email,receivedAt,cancellation);
    await KiwifySubscriptions.BindDirect(db,config,reference,order,subscription,product,email,receivedAt,accessUntil,cancellation);
   }
   await tx.CommitAsync(cancellation);
   return Results.Ok();
  }
 }

 private static bool Matches(string? token,byte[] buffer,int length,byte[] signature)=>
  !string.IsNullOrWhiteSpace(token)&&CryptographicOperations.FixedTimeEquals(
   HMACSHA1.HashData(Encoding.UTF8.GetBytes(token),buffer.AsSpan(0,length)),signature);

 private static JsonElement Object(JsonElement root,string name)=>
  root.ValueKind==JsonValueKind.Object&&root.TryGetProperty(name,out var item)&&item.ValueKind==JsonValueKind.Object?item:default;

 private static string? Field(JsonElement root,string name,int maxLength=128)=>
  root.ValueKind==JsonValueKind.Object&&root.TryGetProperty(name,out var item)&&
  item.ValueKind==JsonValueKind.String&&item.GetString() is {Length:>0} value&&value.Length<=maxLength?value:null;
}
