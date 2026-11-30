using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace Orbe.Server;

internal static class KiwifySubscriptions
{
 private sealed record DirectInput(string Plan);
 private sealed record CompanyInput(string? CompanyName,int? CompanyId);

 internal static void MapKiwifySubscriptions(this WebApplication app)
 {
  app.MapPost("/api/v1/owner/kiwify-checkout",async(Actor actor,OrbeDb db,IConfiguration config,TimeProvider clock)=>{
   var workspace=await db.Settings.AsNoTracking().SingleAsync();
   if(workspace.TrialOwnerId!=actor.Id||workspace.TrialPlan is not ("professional" or "business"))
    throw new ApiError(403,"Abra o espaço de avaliação que você criou para contratar o plano.");
   if(!KiwifyWebhook.ConfiguredFor(config,workspace.TrialPlan))return Results.NotFound();
   var productId=ProductId(config,workspace.TrialPlan);
   var checkout=config[$"Kiwify:Plans:{workspace.TrialPlan}:Checkout"];
   if(productId is null||!Uri.TryCreate(checkout,UriKind.Absolute,out var url)||
      url.Scheme!="https"||url.Host!="pay.kiwify.com.br"||!url.IsDefaultPort||url.UserInfo.Length!=0||url.Query.Length!=0||url.Fragment.Length!=0)
    throw new ApiError(503,"A contratação deste plano ainda está sendo configurada.");
   if(!await db.Users.AnyAsync(u=>u.Id==actor.Id&&u.Active&&u.EmailConfirmed))
    throw new ApiError(403,"Confirme o e-mail antes de contratar.");
   var reference=Guid.NewGuid();
   var expires=clock.GetUtcNow().AddDays(7);
   await db.Database.ExecuteSqlInterpolatedAsync($"""
    INSERT INTO "KiwifyCheckouts" ("Reference","BusinessId","UserId","ProductId","ExpiresAt")
    VALUES ({reference},{db.BusinessId},{actor.Id},{productId.Value},{expires})
    """);
   return Results.Ok(new{url=QueryHelpers.AddQueryString(url.AbsoluteUri,"s1",reference.ToString("N"))});
  }).RequireAuthorization(p=>p.RequireRole(Roles.Owner)).RequireRateLimiting("account");

  var direct=app.MapGroup("/api/v1/kiwify-direct").RequireAuthorization().RequireRateLimiting("account");
  direct.MapGet("/business/companies",async(Actor actor,OrbeDb db,IConfiguration config)=>{
   DirectOffer(config,"business");
   return Results.Ok(await SubscriptionWorkspace.CompanyChoices(db,actor.Id));
  });
  direct.MapGet("/{plan}",async(string plan,Actor actor,OrbeDb db,IConfiguration config,TimeProvider clock)=>{
   var (product,_)=DirectOffer(config,plan);
   var now=clock.GetUtcNow();
   var workspace=await SubscriptionWorkspace.Find(db,actor.Id,plan);
   var active=workspace is not null&&await WorkspacePaidUntil(db,workspace.Id,now)>now;
   var pendingCompany=plan=="business"&&!active&&await PendingCompany(db,actor.Id,product,now) is not null;
   return Results.Ok(new{workspace=active?workspace!.Slug:null,pendingCompany});
  });
  direct.MapPost("/checkout",async(DirectInput input,Actor actor,OrbeDb db,IConfiguration config,TimeProvider clock)=>{
   var (product,url)=DirectOffer(config,input.Plan);
   var now=clock.GetUtcNow();
   await using var tx=await db.Database.BeginTransactionAsync();
   await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"AspNetUsers\" WHERE \"Id\"={actor.Id} FOR UPDATE");
   if(!await db.Users.AnyAsync(u=>u.Id==actor.Id&&u.Active&&u.EmailConfirmed))
    throw new ApiError(403,"Confirme o e-mail antes de contratar.");
   var workspace=await SubscriptionWorkspace.Find(db,actor.Id,input.Plan);
   if(workspace is not null&&await WorkspacePaidUntil(db,workspace.Id,now)>now||
      input.Plan=="business"&&await PendingCompany(db,actor.Id,product,now) is not null)
    throw new ApiError(409,"Já há um pagamento confirmado para este plano. Confira seu acesso.");
   var reference=await db.Database.SqlQuery<Guid>($"""
    SELECT "Reference" AS "Value" FROM "KiwifyCheckouts" WHERE "BusinessId" IS NULL AND "UserId"={actor.Id}
     AND "ProductId"={product} AND "SubscriptionId" IS NULL AND "ExpiresAt">{now}
    ORDER BY "ExpiresAt" DESC LIMIT 1
    """).SingleOrDefaultAsync();
   if(reference==Guid.Empty)
   {
    reference=Guid.NewGuid();
    await db.Database.ExecuteSqlInterpolatedAsync($"""
     INSERT INTO "KiwifyCheckouts" ("Reference","UserId","ProductId","ExpiresAt")
     VALUES ({reference},{actor.Id},{product},{now.AddDays(7)})
     """);
   }
   await tx.CommitAsync();
   return Results.Ok(new{url=QueryHelpers.AddQueryString(url.AbsoluteUri,"s1",reference.ToString("N"))});
  });
  direct.MapPost("/company",async(CompanyInput input,Actor actor,OrbeDb db,IConfiguration config,TimeProvider clock)=>{
   var (product,_)=DirectOffer(config,"business");
   var now=clock.GetUtcNow();
   var pending=await PendingCompany(db,actor.Id,product,now)??throw new ApiError(409,"Aguarde a confirmação do pagamento antes de criar a empresa.");
   await using var tx=await db.Database.BeginTransactionAsync();
   await LockSubscription(db,pending.Subscription);
   await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"AspNetUsers\" WHERE \"Id\"={actor.Id} FOR UPDATE");
   var user=await db.Users.SingleOrDefaultAsync(u=>u.Id==actor.Id&&u.Active&&u.EmailConfirmed)
    ??throw new ApiError(403,"Confirme o e-mail antes de criar a empresa.");
   if(!(await PaidUntil(db,now,pending.Reference)>now))
    throw new ApiError(409,"O pagamento desta assinatura precisa estar ativo.");
   var workspace=await SubscriptionWorkspace.GetOrCreate(db,user,"business",input.CompanyName,now,input.CompanyId);
   await db.Database.ExecuteSqlInterpolatedAsync($"""
    UPDATE "KiwifyCheckouts" SET "BusinessId"={workspace.Id}
    WHERE "Reference"={pending.Reference} AND "UserId"={actor.Id} AND "BusinessId" IS NULL
    """);
   await tx.CommitAsync();
   return Results.Ok(new{workspace=workspace.Slug});
  });
 }

 private static (Guid Product,Uri Url) DirectOffer(IConfiguration config,string plan)
 {
  if(plan is not ("professional" or "business"))throw new ApiError(404,"Plano indisponível.");
  if(!KiwifyWebhook.ConfiguredFor(config,plan)||
     ProductId(config,plan) is not {} product||
     !Uri.TryCreate(config[$"Kiwify:Plans:{plan}:Checkout"],UriKind.Absolute,out var url)||
     url.Scheme!="https"||url.Host!="pay.kiwify.com.br"||!url.IsDefaultPort||url.UserInfo.Length!=0||url.Query.Length!=0||url.Fragment.Length!=0)
   throw new ApiError(404,"A contratação deste plano ainda está sendo configurada.");
  return (product,url);
 }

 private sealed class PendingBinding
 {
  public Guid Reference {get;set;}
  public Guid Subscription {get;set;}
 }

 private static async Task<PendingBinding?> PendingCompany(OrbeDb db,string user,Guid product,DateTimeOffset now)
 {
  var candidates=await db.Database.SqlQuery<PendingBinding>($"""
   SELECT "Reference","SubscriptionId" AS "Subscription" FROM "KiwifyCheckouts" WHERE "BusinessId" IS NULL
    AND "UserId"={user} AND "ProductId"={product} AND "SubscriptionId" IS NOT NULL ORDER BY "ExpiresAt" DESC
   """).ToArrayAsync();
  foreach(var candidate in candidates)
   if(await PaidUntil(db,now,candidate.Reference)>now)return candidate;
  return null;
 }

 internal static Task LockSubscription(OrbeDb db,Guid subscription,CancellationToken cancellation=default)=>
  db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({subscription.ToString()}, 0))",cancellation);

 private static async Task<DateTimeOffset?> WorkspacePaidUntil(OrbeDb db,int workspaceId,DateTimeOffset now)
 {
  var previous=db.BusinessId;
  try{db.BusinessId=workspaceId;return await PaidUntil(db,now);}
  finally{db.BusinessId=previous;}
 }

 internal static Guid? ProductId(IConfiguration config,string plan)
 {
  if(!Guid.TryParse(config[$"Kiwify:Plans:{plan}:ProductId"],out var product)||product==Guid.Empty)return null;
  var other=plan=="professional"?"business":"professional";
  return Guid.TryParse(config[$"Kiwify:Plans:{other}:ProductId"],out var otherProduct)&&product==otherProduct?null:product;
 }

 internal static Task Bind(OrbeDb db,Guid reference,Guid subscription,Guid productId,string email,DateTimeOffset now,CancellationToken cancellation)=>
  db.Database.ExecuteSqlInterpolatedAsync($"""
   UPDATE "KiwifyCheckouts" c SET "SubscriptionId"={subscription}
   FROM "AspNetUsers" u, "Settings" s
   WHERE c."Reference"={reference} AND c."ExpiresAt">{now} AND c."ProductId"={productId}
    AND c."SubscriptionId" IS NULL AND s."Id"=c."BusinessId" AND s."TrialOwnerId"=u."Id"
    AND u."Id"=c."UserId" AND u."Active" AND u."EmailConfirmed" AND u."NormalizedEmail"={email}
    AND NOT EXISTS (SELECT 1 FROM "KiwifyCheckouts" b WHERE b."SubscriptionId"={subscription})
   """,cancellation);

 internal static async Task BindDirect(OrbeDb db,IConfiguration config,Guid reference,Guid order,Guid subscription,Guid product,
  string email,DateTimeOffset now,DateTimeOffset? paidUntil,CancellationToken cancellation)
 {
  var plan=ProductId(config,"professional")==product?"professional":ProductId(config,"business")==product?"business":null;
  if(plan is null||!(paidUntil>now))return;
  var userId=await db.Database.SqlQuery<string>($"""
   SELECT c."UserId" AS "Value" FROM "KiwifyCheckouts" c JOIN "AspNetUsers" u ON u."Id"=c."UserId"
   WHERE c."Reference"={reference} AND c."BusinessId" IS NULL AND c."ProductId"={product}
    AND c."ExpiresAt">{now} AND c."SubscriptionId" IS NULL AND u."Active" AND u."EmailConfirmed" AND u."NormalizedEmail"={email}
    AND NOT EXISTS (SELECT 1 FROM "KiwifyCheckouts" b WHERE b."SubscriptionId"={subscription})
    AND NOT EXISTS (SELECT 1 FROM "KiwifyWebhookEvents" x WHERE x."SubscriptionId"={subscription} AND x."OrderId"={order}
     AND (x."ProductId" IS NULL OR x."ProductId"={product})
     AND (x."Kind" IN ('order_refunded','chargeback') OR (x."Kind"='subscription_canceled' AND x."OrderStatus" IN ('refunded','chargedback'))))
   """).SingleOrDefaultAsync(cancellation);
  if(userId is null)return;
  await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"AspNetUsers\" WHERE \"Id\"={userId} FOR UPDATE",cancellation);
  var user=await db.Users.SingleOrDefaultAsync(u=>u.Id==userId&&u.Active&&u.EmailConfirmed&&u.NormalizedEmail==email,cancellation);
  if(user is null)return;
  var workspace=plan=="professional"?await SubscriptionWorkspace.GetOrCreate(db,user,plan,null,now):
   await SubscriptionWorkspace.Find(db,user.Id,plan);
  await db.Database.ExecuteSqlInterpolatedAsync($"""
   UPDATE "KiwifyCheckouts" SET "SubscriptionId"={subscription},"BusinessId"={workspace?.Id}
    WHERE "Reference"={reference} AND "SubscriptionId" IS NULL
   """,cancellation);
 }

 internal sealed class PaymentAccess
 {
  public DateTimeOffset? PaidThrough {get;set;}
  public DateTimeOffset? AccessThrough {get;set;}
 }

 internal static async Task<DateTimeOffset?> PaidUntil(OrbeDb db,DateTimeOffset now,Guid reference=default)=>
  (await Access(db,now,reference)).AccessThrough;

 internal static Task<PaymentAccess> Access(OrbeDb db,DateTimeOffset now,Guid reference=default)=>
  db.Database.SqlQuery<PaymentAccess>($"""
   SELECT MAX(p."AccessUntil") AS "PaidThrough", MAX(GREATEST(p."AccessUntil", CASE WHEN
     EXISTS (SELECT 1 FROM "KiwifyWebhookEvents" l WHERE l."SubscriptionId"=c."SubscriptionId"
       AND (l."ProductId" IS NULL OR l."ProductId"=c."ProductId")
       AND l."Kind"='subscription_late' AND l."AccessUntil"=p."AccessUntil")
     AND NOT EXISTS (SELECT 1 FROM "KiwifyWebhookEvents" x WHERE x."SubscriptionId"=c."SubscriptionId"
       AND (x."ProductId" IS NULL OR x."ProductId"=c."ProductId")
       AND x."Kind"='subscription_canceled' AND x."AccessUntil">=p."AccessUntil")
     THEN p."AccessUntil"+INTERVAL '120 hours' ELSE p."AccessUntil" END)) AS "AccessThrough"
   FROM "KiwifyCheckouts" c JOIN "KiwifyWebhookEvents" p ON p."SubscriptionId"=c."SubscriptionId"
   WHERE (({reference}={Guid.Empty} AND c."BusinessId"={db.BusinessId}) OR c."Reference"={reference}) AND p."OrderStatus"='paid'
    AND (p."ProductId"=c."ProductId" OR (p."ProductId" IS NULL AND p."Kind"='subscription_renewed' AND c."ProductId" IS NOT NULL)
      OR (c."ProductId" IS NULL AND p."PlanId"=c."PlanId"))
    AND p."Kind" IN ('order_approved','subscription_renewed') AND p."AccessUntil">{now.AddDays(-5)}
    AND NOT EXISTS (SELECT 1 FROM "KiwifyWebhookEvents" r WHERE r."OrderId"=p."OrderId"
     AND r."SubscriptionId"=p."SubscriptionId" AND (r."ProductId" IS NULL OR r."ProductId"=c."ProductId")
     AND (r."Kind" IN ('order_refunded','chargeback') OR
      (r."Kind"='subscription_canceled' AND r."OrderStatus" IN ('refunded','chargedback'))))
   """).SingleAsync();
}
