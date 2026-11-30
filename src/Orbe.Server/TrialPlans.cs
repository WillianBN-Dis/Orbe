using Microsoft.EntityFrameworkCore;

namespace Orbe.Server;

public sealed record TrialStartInput(string Plan,string? CompanyName);
internal sealed class AvailableAfterExpiration { }

public static class TrialPlans
{
 internal static bool Expired(BusinessSettings settings,DateTimeOffset now)=>settings.TrialUntil is {} end&&end<=now;
 internal static ApiError ExpirationError()=>new(403,"O acesso terminou. Consulte a agenda e ajuste os atendimentos já marcados.");
 internal static async Task RequireActive(OrbeDb db,DateTimeOffset now)
 {
  var trialUntil=await db.Settings.Select(x=>x.TrialUntil).SingleOrDefaultAsync();
  if(trialUntil<=now&&!(await KiwifySubscriptions.PaidUntil(db,now)>now))throw ExpirationError();
 }
 internal static async Task<bool> ReservationsOpen(OrbeDb db,BusinessSettings settings,DateTimeOffset now)=>
  settings.PublicBookingOpen&&settings.ComplimentaryRevokedAt is null&&
  (!Expired(settings,now)||await KiwifySubscriptions.PaidUntil(db,now)>now);

 internal static async Task RequireSeat(OrbeDb db)
 {
  var limit=await db.Settings.Select(x=>x.AgendaLimit).SingleAsync();
  if(limit is not null&&await db.Employees.CountAsync(x=>x.Enabled)>=limit)
   throw new ApiError(409,$"Esta empresa já tem {limit} agendas ativas. Desative uma agenda para liberar uma vaga.");
 }

 internal static Task LockCompany(OrbeDb db)=>
  db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"Settings\" WHERE \"Id\"={db.BusinessId} FOR UPDATE");

 public static void MapTrialPlans(this WebApplication app)
 {
  var enabled=app.Configuration.GetValue<bool>("Trials:Enabled");
  app.MapGet("/api/v1/public/trials",()=>Results.Ok(new{enabled}));
  app.MapGet("/api/v1/team/access",async(OrbeDb db,TimeProvider clock,Actor actor,IConfiguration config)=>{
   var row=await db.Settings.AsNoTracking().SingleAsync();
   var now=clock.GetUtcNow();
   var payment=row.TrialPlan is null?null:await KiwifySubscriptions.Access(db,now);
   var paidUntil=payment?.AccessThrough;
   var paid=paidUntil>now;
   var renewalGraceUntil=paid&&payment?.PaidThrough<=now&&row.TrialOwnerId==actor.Id?paidUntil:null;
   var checkoutAvailable=row.TrialPlan is {} plan&&row.TrialOwnerId==actor.Id&&KiwifyWebhook.ConfiguredFor(config,plan)&&
    KiwifySubscriptions.ProductId(config,plan) is not null&&
    !string.IsNullOrWhiteSpace(config[$"Kiwify:Plans:{plan}:Checkout"]);
   return Results.Ok(new{row.TrialPlan,row.TrialUntil,row.AgendaLimit,paid,paidUntil,renewalGraceUntil,checkoutAvailable,expired=Expired(row,now)&&!paid,
    complimentary=row.ComplimentaryOwnerId!=null,complimentaryActive=row.ComplimentaryOwnerId!=null&&row.ComplimentaryRevokedAt==null});
  }).RequireAuthorization(p=>p.RequireRole(Roles.Owner,Roles.Staff));
  app.MapPost("/api/v1/trials",async(TrialStartInput input,Actor actor,OrbeDb db,TimeProvider clock)=>{
   if(!enabled)throw new ApiError(404,"A avaliação ainda não está disponível.");
   if(input.Plan is not ("professional" or "business"))throw new ApiError(400,"Escolha o plano da avaliação.");
   var user=await db.Users.SingleAsync(x=>x.Id==actor.Id);
   if(!user.Active||(!user.EmailConfirmed&&!(app.Environment.IsEnvironment("Testing")&&app.Configuration.GetValue<bool>("Preview:AllowUnverifiedClients"))))
    throw new ApiError(403,"Confirme seu e-mail antes de iniciar o teste.");
   var company=input.Plan=="business";
   var name=company?input.CompanyName?.Trim():user.FullName.Trim();
   if(string.IsNullOrWhiteSpace(name)||name.Length>150)throw new ApiError(400,"Informe um nome válido para o espaço de trabalho.");
   await using var tx=await db.Database.BeginTransactionAsync();
   await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"AspNetUsers\" WHERE \"Id\"={user.Id} FOR UPDATE");
   var existing=await db.Settings.IgnoreQueryFilters().SingleOrDefaultAsync(x=>x.TrialOwnerId==user.Id&&x.TrialPlan==input.Plan);
   if(existing is not null)return Results.Ok(new{existing.Name,existing.Slug,existing.TrialUntil});
   var row=new BusinessSettings{Id=0,Name=name,Slug="teste-"+Guid.NewGuid().ToString("N"),ImportCompleted=true,
    ListedInDirectory=false,TrialPlan=input.Plan,TrialOwnerId=user.Id,TrialUntil=clock.GetUtcNow().AddDays(30),AgendaLimit=company?5:1};
   db.Settings.Add(row);
   await db.SaveChangesAsync();
   db.BusinessId=row.Id;
   db.Employees.Add(new Employee{UserId=user.Id,DisplayName=user.FullName,Administrator=true,Enabled=!company,AcceptsOnlineBookings=!company});
   await db.SaveChangesAsync();
   await tx.CommitAsync();
   return Results.Ok(new{row.Name,row.Slug,row.TrialUntil});
  }).RequireAuthorization().RequireRateLimiting("account");
 }

 public static async Task ProtectExpiredWorkspace(HttpContext context,RequestDelegate next)
 {
  var request=context.Request;
  var path=request.Path;
  if((path.StartsWithSegments("/api/v1/team")||path.StartsWithSegments("/api/v1/owner"))&&
     !(HttpMethods.IsGet(request.Method)||HttpMethods.IsHead(request.Method)||HttpMethods.IsOptions(request.Method))&&
     !(path.StartsWithSegments("/api/v1/team/appointments",out var item)&&item.HasValue&&HttpMethods.IsPut(request.Method))&&
     !path.Equals("/api/v1/team/push-device",StringComparison.OrdinalIgnoreCase)&&
     !path.Equals("/api/v1/owner/kiwify-checkout",StringComparison.OrdinalIgnoreCase))
  {
   var db=context.RequestServices.GetRequiredService<OrbeDb>();
   var time=context.RequestServices.GetRequiredService<TimeProvider>();
   var access=await db.Settings.Select(x=>new{x.TrialUntil,x.ComplimentaryRevokedAt}).SingleOrDefaultAsync();
   if(access?.ComplimentaryRevokedAt is not null)throw new ApiError(403,"A concessão profissional foi encerrada.");
   var now=time.GetUtcNow();
   if(context.GetEndpoint()?.Metadata.GetMetadata<AvailableAfterExpiration>() is null&&
      access?.TrialUntil is {} end&&end<=now&&!(await KiwifySubscriptions.PaidUntil(db,now)>now))
    throw ExpirationError();
  }
  await next(context);
 }
}
