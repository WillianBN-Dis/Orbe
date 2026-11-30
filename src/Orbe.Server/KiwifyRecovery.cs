using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Orbe.Server;

internal static class KiwifyRecovery
{
 private sealed record RequestInput(string Email,string Plan);
 private sealed record ConfirmInput(string Token,string? CompanyName,int? CompanyId);
 private sealed record Claim(string UserId,string Plan,Guid Product,Guid Subscription,string EmailKey,DateTimeOffset Expires);

 internal static string? EmailKey(IConfiguration config,string? email)
 {
  var key=config["Kiwify:RecoveryKey"];
  if(key is not {Length:>=32}||string.IsNullOrWhiteSpace(email))return null;
  return Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(key),Encoding.UTF8.GetBytes(email.Trim().ToUpperInvariant())));
 }

 internal static void MapKiwifyRecovery(this WebApplication app)
 {
  var routes=app.MapGroup("/api/v1/kiwify-recovery").RequireAuthorization().RequireRateLimiting("account");
  routes.MapPost("/request",async(RequestInput input,Actor actor,OrbeDb db,IConfiguration config,IDataProtectionProvider protection,
   AuthService auth,IEmailDelivery email,TimeProvider clock)=>{
   var address=input.Email?.Trim();
   if(address is null||address.Length>254||!MailAddress.TryCreate(address,out var parsed)||parsed.Address!=address||
      input.Plan is not ("professional" or "business"))throw new ApiError(400,"Confira o plano e o e-mail usado na compra.");
   var product=RequireProduct(config,input.Plan);
   var key=EmailKey(config,address)!;
   var now=clock.GetUtcNow();
   var user=await VerifiedUser(db,actor);
   if(!email.Ready)throw new ApiError(503,"O envio de confirmação está temporariamente indisponível.");
   var candidates=await Eligible(db,product,key,now).Take(2).ToArrayAsync();
   if(candidates.Length==1)
   {
    var claim=new Claim(user.Id,input.Plan,product,candidates[0],key,now.AddMinutes(30));
    var token=Protector(protection).Protect(JsonSerializer.Serialize(claim));
    var url=auth.Link("vincular-compra",user.Id,token)+"&plano="+input.Plan;
    await email.Send(address,"Confirme o vínculo da sua compra no Orbe",
     "Foi solicitado o vínculo de uma assinatura à conta Orbe "+user.Email+". Confirme somente se essa conta é sua. O link vale por 30 minutos: "+url);
   }
   return Results.Ok(new{message="Se houver uma compra disponível, você receberá um link no e-mail usado no pagamento."});
  });
  routes.MapPost("/confirm",async(ConfirmInput input,Actor actor,OrbeDb db,IConfiguration config,IDataProtectionProvider protection,TimeProvider clock)=>{
   if(input.Token is not {Length:>0 and <=4096})throw new ApiError(400,AuthService.InvalidLink);
   Claim? claim;
   try{claim=JsonSerializer.Deserialize<Claim>(Protector(protection).Unprotect(input.Token));}
   catch(Exception ex) when(ex is CryptographicException or JsonException){throw new ApiError(400,AuthService.InvalidLink);}
   var now=clock.GetUtcNow();
   if(claim is null||claim.UserId!=actor.Id||claim.Expires<=now||claim.Plan is not ("professional" or "business")||
      RequireProduct(config,claim.Plan)!=claim.Product)throw new ApiError(400,AuthService.InvalidLink);
   await using var tx=await db.Database.BeginTransactionAsync();
   await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({claim.Subscription.ToString()}, 0))");
   await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"AspNetUsers\" WHERE \"Id\"={actor.Id} FOR UPDATE");
   var user=await VerifiedUser(db,actor);
   if(!await Eligible(db,claim.Product,claim.EmailKey,now).ContainsAsync(claim.Subscription))
    throw new ApiError(409,"Esta compra já foi vinculada ou não tem um pagamento vigente.");
   var workspace=await SubscriptionWorkspace.GetOrCreate(db,user,claim.Plan,input.CompanyName,now,input.CompanyId);
   await db.Database.ExecuteSqlInterpolatedAsync($"""
    INSERT INTO "KiwifyCheckouts" ("Reference","BusinessId","UserId","ProductId","ExpiresAt","SubscriptionId")
    VALUES ({Guid.NewGuid()},{workspace.Id},{user.Id},{claim.Product},{now},{claim.Subscription})
    """);
   await tx.CommitAsync();
   return Results.Ok(new{workspace.Slug,workspace.Name});
  });
 }

 private static Guid RequireProduct(IConfiguration config,string plan)=>
  KiwifyWebhook.ConfiguredFor(config,plan)&&EmailKey(config,"probe") is not null&&KiwifySubscriptions.ProductId(config,plan) is {} product
   ?product:throw new ApiError(404,"A recuperação deste plano ainda não está disponível.");

 private static async Task<AppUser> VerifiedUser(OrbeDb db,Actor actor)=>
  await db.Users.SingleOrDefaultAsync(x=>x.Id==actor.Id&&x.Active&&x.EmailConfirmed)
   ??throw new ApiError(403,"Confirme seu e-mail do Orbe antes de vincular a compra.");

 private static IDataProtector Protector(IDataProtectionProvider protection)=>protection.CreateProtector("Orbe.Kiwify.Recovery.v1");

 private static IQueryable<Guid> Eligible(OrbeDb db,Guid product,string emailKey,DateTimeOffset now)=>
  db.Database.SqlQuery<Guid>($"""
   SELECT DISTINCT p."SubscriptionId" AS "Value"
   FROM "KiwifyWebhookEvents" p
   WHERE p."BuyerEmailKey"={emailKey} AND p."ProductId"={product} AND p."OrderStatus"='paid'
    AND p."Kind" IN ('order_approved','subscription_renewed') AND p."AccessUntil">{now}
    AND NOT EXISTS (SELECT 1 FROM "KiwifyCheckouts" c WHERE c."SubscriptionId"=p."SubscriptionId")
    AND NOT EXISTS (SELECT 1 FROM "KiwifyWebhookEvents" r WHERE r."OrderId"=p."OrderId"
     AND r."SubscriptionId"=p."SubscriptionId" AND (r."ProductId" IS NULL OR r."ProductId"=p."ProductId")
     AND (r."Kind" IN ('order_refunded','chargeback') OR
      (r."Kind"='subscription_canceled' AND r."OrderStatus" IN ('refunded','chargedback'))))
   """);
}
