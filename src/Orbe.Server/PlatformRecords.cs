using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;

namespace Orbe.Server;

public sealed class PlatformRecord
{
 public required string Id {get;init;}
 public required string Name {get;init;}
 public string? EmployeeId {get;init;}
 public string? ClientId {get;init;}
 public string? ServiceId {get;init;}
 public string? RecordId {get;init;}
 public string? ActorId {get;init;}
 public string? Fields {get;init;}
 public DateTimeOffset? OccurredAt {get;init;}
}

public static class PlatformRecords
{
 public sealed record AccountChangeInput(string FullName,bool? Active,string Version);

 public static void MapPlatformRecords(this WebApplication app)
 {
  app.MapGet("/api/v1/platform/records/{kind}",async(string kind,int businessId,string? q,int? offset,Actor actor,OrbeDb db)=>{
   Businesses.RequirePlatform(actor);
   if(!await db.Settings.IgnoreQueryFilters().AnyAsync(x=>x.Id==businessId))throw new ApiError(404,"Empresa não encontrada.");
   if(q?.Length>150||offset is <0 or >100000)throw new ApiError(400,"Confira a busca.");
   db.BusinessId=businessId;
   IQueryable<PlatformRecord> query=kind switch{
    "accounts"=>Accounts(db)
     .Select(x=>new PlatformRecord{Id=x.Id,Name=x.FullName,EmployeeId=null,ClientId=null,ServiceId=null}),
    "employees"=>db.Employees.Select(x=>new PlatformRecord{Id=x.Id,Name=x.DisplayName,EmployeeId=null,ClientId=x.UserId,ServiceId=null}),
    "services"=>from service in db.Services
     join link in db.EmployeeServices on service.Id equals link.ServiceId into links
     from link in links.DefaultIfEmpty()
     select new PlatformRecord{Id=service.Id,Name=link.Name??service.Name,EmployeeId=link.EmployeeId,ClientId=null,ServiceId=null},
    "clients"=>db.ClientCards.Select(x=>new PlatformRecord{Id=x.Id,Name=x.Name,EmployeeId=x.EmployeeId,ClientId=x.ClientId,ServiceId=null}),
    "appointments"=>db.Appointments.Select(x=>new PlatformRecord{Id=x.Id,Name=x.Title,EmployeeId=x.EmployeeId,ClientId=x.ClientId,ServiceId=x.ServiceId}),
    "audit"=>db.RecordAudits.Select(x=>new PlatformRecord{Id=x.Id.ToString(),Name=x.Action,EmployeeId=null,ClientId=null,ServiceId=null,
     RecordId=x.RecordId,ActorId=x.ActorId,Fields=x.Fields,OccurredAt=x.OccurredAt}),
    _=>throw new ApiError(404,"Tipo de registro indisponível.")
   };
   if(!string.IsNullOrWhiteSpace(q)){
    var pattern="%"+q.Trim().Replace("\\","\\\\").Replace("%","\\%").Replace("_","\\_")+"%";
    query=kind=="audit"?query.Where(x=>EF.Functions.ILike(x.Name,pattern)||x.RecordId==q||x.ActorId==q)
     :query.Where(x=>EF.Functions.ILike(x.Name,pattern)||x.Id==q||x.EmployeeId==q||x.ClientId==q||x.ServiceId==q);
   }
   var order=kind=="audit"?query.OrderByDescending(x=>x.OccurredAt):query.OrderBy(x=>x.Name);
   return await order.ThenBy(x=>x.Id).ThenBy(x=>x.EmployeeId).Skip(offset??0).Take(51).ToArrayAsync();
  }).RequireAuthorization();
  var accounts=app.MapGroup("/api/v1/platform/accounts").RequireAuthorization();
  accounts.MapGet("/{id}",async(string id,Actor actor,UserManager<AppUser> users)=>{
   Businesses.RequirePlatform(actor);
   var user=await users.FindByIdAsync(id)??throw new ApiError(404,"Conta não encontrada.");
   return Results.Ok(new{user.FullName,user.Email,user.Active,user.EmailConfirmed,version=AccountVersion(user),
    protectedAccount=await users.IsInRoleAsync(user,Roles.Owner)});
  });
  accounts.MapPut("/{id}",async(string id,AccountChangeInput input,int businessId,Actor actor,OrbeDb db,
   UserManager<AppUser> users,TimeProvider clock)=>{
   Businesses.RequirePlatform(actor);
   if(string.IsNullOrWhiteSpace(input.FullName)||input.FullName.Trim().Length>150||input.Active is not bool active)
    throw new ApiError(400,"Confira o nome e o estado da conta.");
   if(!await db.Settings.IgnoreQueryFilters().AnyAsync(x=>x.Id==businessId))throw new ApiError(404,"Empresa não encontrada.");
   db.BusinessId=businessId;
   if(!await Accounts(db).AnyAsync(x=>x.Id==id))throw new ApiError(404,"A conta não está vinculada a esta empresa.");
   await using var tx=await db.Database.BeginTransactionAsync();
   await db.Database.ExecuteSqlRawAsync("SELECT 1 FROM \"Settings\" WHERE \"Id\"=1 FOR UPDATE");
   await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"AspNetUsers\" WHERE \"Id\"={id} FOR UPDATE");
   var user=await users.FindByIdAsync(id)??throw new ApiError(404,"Conta não encontrada.");
   if(await users.IsInRoleAsync(user,Roles.Owner))throw new ApiError(403,"Altere o cadastro da administração global na própria conta.");
   if(AccountVersion(user)!=input.Version)throw new ApiError(409,"A conta mudou. Atualize os dados.");
   if(!active&&await db.Employees.IgnoreQueryFilters().AnyAsync(x=>x.UserId==id&&x.Administrator&&
      !db.Employees.IgnoreQueryFilters().Any(y=>y.BusinessId==x.BusinessId&&y.UserId!=id&&y.Administrator&&y.User.Active)))
    throw new ApiError(409,"Transfira a administração das empresas desta conta antes de desativá-la.");
   var name=input.FullName.Trim();
   var stateChanged=user.Active!=active;
   var fields=new List<string>();
   if(user.FullName!=name){user.FullName=name;fields.Add("Nome");}
   if(stateChanged){user.Active=active;fields.Add("Estado da conta");}
   if(fields.Count>0){
    if(stateChanged)AuthService.Check(await users.UpdateSecurityStampAsync(user));
    else AuthService.Check(await users.UpdateAsync(user));
    RecordAudit.Add(db,actor,clock.GetUtcNow(),id,"Conta editada",string.Join(", ",fields));
    await db.SaveChangesAsync();
   }
   await tx.CommitAsync();
   return Results.NoContent();
  });
 }

 private static IQueryable<AppUser> Accounts(OrbeDb db)=>db.Users.Where(u=>db.Employees.Any(e=>e.UserId==u.Id)||
  db.ClientCards.Any(c=>c.ClientId==u.Id)||db.Appointments.Any(a=>a.ClientId==u.Id));
 private static string AccountVersion(AppUser user)=>Secrets.Hash(user.ConcurrencyStamp??user.Id);
}
