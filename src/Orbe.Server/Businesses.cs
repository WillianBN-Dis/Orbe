using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Orbe.Server;

public sealed record BusinessInput(string Name,string Slug,string OwnerUsername);
public sealed record BusinessAddressInput(Guid Version,string Name,string Slug);
public sealed record DirectoryVisibilityInput(Guid Version,bool Listed,bool? Independent=null);
public sealed record MembershipInput(string Username,bool Administrator=false);

public static class Businesses
{
 internal static bool SupportsCompanyClients(BusinessSettings space)=>space.TrialPlan=="business"||
  space.TrialPlan!="professional"&&space.ComplimentaryOwnerId is null&&!space.IndependentListing;

 internal static void RequirePlatform(Actor actor)
 {
  if(!actor.User.HasClaim("orbe:platform-owner","true"))throw new ApiError(403,"Acesso exclusivo da administração do Orbe.");
 }
 private static string NormalizeAddress(string? value)
 {
  var slug=value?.Trim().ToLowerInvariant();
  if(slug is null||!Regex.IsMatch(slug,"^[a-z0-9](?:[a-z0-9-]{1,58}[a-z0-9])$")||
     slug is "planos" or "testar-plano" or "assinar" or "ja-paguei" or "vincular-compra" or "api" or "health" or "entrar" or "equipe" or "confirmar-email" or "vincular-ficha" or "ativar-profissional" or "redefinir-senha" or "recuperar-senha")
   throw new ApiError(400,"Confira o endereço da empresa.");
  return slug;
 }
 public static async Task Select(HttpContext context,RequestDelegate next)
 {
  if(!context.Request.Path.StartsWithSegments("/api/v1")){await next(context);return;}
  var db=context.RequestServices.GetRequiredService<OrbeDb>();
  var slug=context.Request.Headers["X-Orbe-Business"].ToString();
  if(slug.Length>60)throw new ApiError(400,"Endereço da empresa inválido.");
  if(slug.Length>0&&!context.Request.Path.Equals("/api/v1/public/connection",StringComparison.OrdinalIgnoreCase))
  {
   db.BusinessId=await db.Settings.IgnoreQueryFilters().Where(x=>x.Slug==slug).Select(x=>x.Id).SingleOrDefaultAsync();
   if(db.BusinessId==0)throw new ApiError(404,"Empresa não encontrada.");
  }
  if(context.User.Identity is ClaimsIdentity identity&&context.User.FindFirstValue(ClaimTypes.NameIdentifier) is {} user)
  {
   if(context.User.IsInRole(Roles.Owner))identity.AddClaim(new("orbe:platform-owner","true"));
   if(!context.User.IsInRole(Roles.Owner))
   {
    foreach(var role in identity.FindAll(ClaimTypes.Role).Where(x=>x.Value is Roles.Owner or Roles.Staff).ToArray())identity.RemoveClaim(role);
    var member=await db.Employees.SingleOrDefaultAsync(x=>x.UserId==user&&(x.Enabled||x.Administrator));
    if(member is not null)identity.AddClaim(new(ClaimTypes.Role,db.BusinessId!=1&&member.Administrator?Roles.Owner:Roles.Staff));
   }
  }
  await next(context);
 }

 public static void MapBusinesses(this WebApplication app)
 {
  var api=app.MapGroup("/api/v1");
  api.MapGet("/public/businesses",async(string? q,string? kind,OrbeDb db)=>{
   var query=db.Settings.IgnoreQueryFilters().Where(x=>x.ListedInDirectory);
   if(kind=="companies")query=query.Where(x=>x.TrialPlan!="professional"&&x.ComplimentaryOwnerId==null&&!x.IndependentListing);
   if(kind=="professionals")query=query.Where(x=>x.TrialPlan=="professional"||x.ComplimentaryOwnerId!=null||x.IndependentListing);
   string? pattern=null;
   if(!string.IsNullOrWhiteSpace(q))
   {
    var term=q.Trim();
    if(term.Length>100)throw new ApiError(400,"Nome muito longo.");
    pattern="%"+term.Replace("\\","\\\\").Replace("%","\\%").Replace("_","\\_")+"%";
   }
   if(kind=="professionals"){
    return Results.Ok(await (from workspace in query
     join person in db.Employees.IgnoreQueryFilters() on workspace.Id equals person.BusinessId
     where person.Enabled&&person.AcceptsOnlineBookings&&person.User.Active
      &&(pattern==null||EF.Functions.ILike(person.DisplayName,pattern)||EF.Functions.ILike(workspace.Name,pattern)||EF.Functions.ILike(workspace.Slug,pattern))
     orderby person.DisplayName,workspace.Slug,person.Id
     select new{workspace.Slug,Name=person.DisplayName,WorkspaceName=workspace.Name,EmployeeId=person.Id})
     .Take(30).ToArrayAsync());
   }
   if(pattern is not null)query=query.Where(x=>EF.Functions.ILike(x.Name,pattern)||EF.Functions.ILike(x.Slug,pattern));
   return Results.Ok(await query.OrderBy(x=>x.Name).ThenBy(x=>x.Slug).Take(30).Select(x=>new{x.Slug,x.Name}).ToArrayAsync());
  });
  api.MapGet("/businesses/mine",async(Actor actor,OrbeDb db)=>{
   var platform=actor.User.HasClaim("orbe:platform-owner","true");
   return await (from e in db.Employees.IgnoreQueryFilters() join b in db.Settings.IgnoreQueryFilters() on e.BusinessId equals b.Id
    where e.UserId==actor.Id&&(e.Enabled||e.Administrator) select new{b.Name,b.Slug}).Union(
    db.Settings.IgnoreQueryFilters().Where(b=>platform).Select(b=>new{b.Name,b.Slug}))
    .OrderBy(x=>x.Name).ToArrayAsync();
  }).RequireAuthorization();
  api.MapGet("/platform/businesses",async(Actor actor,OrbeDb db)=>{
   RequirePlatform(actor);
   return await db.Settings.IgnoreQueryFilters().AsNoTracking().OrderBy(x=>x.Name).Select(x=>new{x.Id,x.Name,x.Slug,x.ListedInDirectory,x.IndependentListing,
    automaticIndependent=x.TrialPlan=="professional"||x.ComplimentaryOwnerId!=null,x.Version}).ToArrayAsync();
  }).RequireAuthorization();
  api.MapPut("/platform/businesses/{id:int}/visibility",async(int id,DirectoryVisibilityInput input,Actor actor,OrbeDb db,TimeProvider clock)=>{
   RequirePlatform(actor);
   var version=Guid.NewGuid();
   await using var tx=await db.Database.BeginTransactionAsync();
   var changed=await db.Settings.IgnoreQueryFilters().Where(x=>x.Id==id&&x.Version==input.Version)
    .ExecuteUpdateAsync(change=>change.SetProperty(x=>x.ListedInDirectory,input.Listed)
     .SetProperty(x=>x.IndependentListing,x=>input.Independent??x.IndependentListing).SetProperty(x=>x.Version,version));
   if(changed==0)throw new ApiError(409,"A empresa mudou. Atualize a lista.");
   db.BusinessId=id;
   RecordAudit.Add(db,actor,clock.GetUtcNow(),id.ToString(),"Visibilidade alterada",
    input.Independent is null?"Visibilidade na busca":"Visibilidade e categoria na busca");
   await db.SaveChangesAsync();
   await tx.CommitAsync();
   return Results.Ok(new{version,listedInDirectory=input.Listed});
  }).RequireAuthorization();
  api.MapPut("/platform/businesses/{id:int}",async(int id,BusinessAddressInput input,Actor actor,OrbeDb db,TimeProvider clock)=>{
   RequirePlatform(actor);
   var slug=NormalizeAddress(input.Slug);
   if(string.IsNullOrWhiteSpace(input.Name)||input.Name.Trim().Length>150)throw new ApiError(400,"Confira o nome da empresa.");
   await using var tx=await db.Database.BeginTransactionAsync();
   await db.Database.ExecuteSqlRawAsync("SELECT 1 FROM \"Settings\" WHERE \"Id\"=1 FOR UPDATE");
   var row=await db.Settings.IgnoreQueryFilters().SingleOrDefaultAsync(x=>x.Id==id)??throw new ApiError(404,"Empresa não encontrada.");
   if(row.Version!=input.Version)throw new ApiError(409,"A empresa mudou. Atualize a lista.");
   if(row.Id==1&&row.Slug!=slug)throw new ApiError(400,"O endereço do espaço principal é fixo.");
   if(await db.Settings.IgnoreQueryFilters().AnyAsync(x=>x.Id!=id&&x.Slug==slug))throw new ApiError(409,"Este endereço já está em uso.");
   row.Name=input.Name.Trim();
   row.Slug=slug;
   row.Version=Guid.NewGuid();
   db.BusinessId=id;
   RecordAudit.Add(db,actor,clock.GetUtcNow(),id.ToString(),"Empresa editada","Nome e endereço público");
   await db.SaveChangesAsync();await tx.CommitAsync();
   return Results.Ok(new{row.Name,row.Slug,row.Version});
  }).RequireAuthorization();
  api.MapPost("/platform/businesses",async(BusinessInput input,Actor actor,OrbeDb db,UserManager<AppUser> users,TimeProvider clock)=>{
   if(!actor.User.HasClaim("orbe:platform-owner","true"))throw new ApiError(403,"Acesso exclusivo da administração do Orbe.");
   if(db.BusinessId!=1)throw new ApiError(400,"Abra o espaço principal para cadastrar empresas.");
   var slug=input.Slug?.Trim().ToLowerInvariant();
   if(slug is null||!Regex.IsMatch(slug,"^[a-z0-9](?:[a-z0-9-]{1,58}[a-z0-9])$")||
      slug is "orbe" or "planos" or "testar-plano" or "assinar" or "ja-paguei" or "vincular-compra" or "api" or "health" or "entrar" or "equipe" or "confirmar-email" or "vincular-ficha" or "ativar-profissional" or "redefinir-senha" or "recuperar-senha"||
      string.IsNullOrWhiteSpace(input.Name)||input.Name.Trim().Length>150)
    throw new ApiError(400,"Confira o nome e o endereço da empresa.");
   var owner=await users.FindByNameAsync(input.OwnerUsername)??await users.FindByEmailAsync(input.OwnerUsername);
   if(owner is null||!owner.Active||!owner.EmailConfirmed)throw new ApiError(400,"Selecione uma conta ativa e confirmada.");
   await using var tx=await db.Database.BeginTransactionAsync();
   await db.Database.ExecuteSqlRawAsync("SELECT 1 FROM \"Settings\" WHERE \"Id\"=1 FOR UPDATE");
   if(await db.Settings.IgnoreQueryFilters().AnyAsync(x=>x.Slug==slug))throw new ApiError(409,"Este endereço de empresa já está em uso.");
   var b=new BusinessSettings{Id=0,Name=input.Name.Trim(),Slug=slug,ImportCompleted=true};
   db.Settings.Add(b);await db.SaveChangesAsync();
   db.BusinessId=b.Id;
   var administrator=new Employee{UserId=owner.Id,DisplayName=owner.FullName,Administrator=true};
   db.Employees.Add(administrator);
   await MembershipCatalog.Copy(db,administrator);
   RecordAudit.Add(db,actor,clock.GetUtcNow(),b.Id.ToString(),"Empresa cadastrada","Nome, endereço público e administrador");
   await db.SaveChangesAsync();await tx.CommitAsync();
   return Results.Ok(new{b.Name,b.Slug});
  }).RequireAuthorization();
  api.MapPost("/owner/memberships",async(MembershipInput input,OrbeDb db,UserManager<AppUser> users,Actor actor,TimeProvider clock)=>{
   var user=await users.FindByNameAsync(input.Username)??await users.FindByEmailAsync(input.Username);
   if(user is null||!user.Active||!user.EmailConfirmed)throw new ApiError(400,"Selecione uma conta ativa e confirmada.");
   await using var tx=await db.Database.BeginTransactionAsync();
   await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"Settings\" WHERE \"Id\"={db.BusinessId} FOR UPDATE");
   if(await db.Employees.AnyAsync(x=>x.UserId==user.Id))throw new ApiError(409,"A conta já faz parte da empresa.");
   await TrialPlans.RequireSeat(db);
   var employee=new Employee{UserId=user.Id,DisplayName=user.FullName,Administrator=input.Administrator&&db.BusinessId!=1};
   db.Employees.Add(employee);await MembershipCatalog.Copy(db,employee);
   RecordAudit.Add(db,actor,clock.GetUtcNow(),employee.Id,"Profissional vinculado","Agenda e permissão administrativa");
   await db.SaveChangesAsync();await tx.CommitAsync();
   return Results.Ok(new{employee.Id,employee.DisplayName});
  }).RequireAuthorization(p=>p.RequireRole(Roles.Owner));
  api.MapDelete("/owner/memberships/{id}",async(string id,[Microsoft.AspNetCore.Mvc.FromBody] VersionInput input,Actor actor,OrbeDb db,TimeProvider clock)=>{
   await using var tx=await db.Database.BeginTransactionAsync();
   await db.Database.ExecuteSqlRawAsync("SELECT 1 FROM \"Settings\" WHERE \"Id\"=1 FOR UPDATE");
   await TrialPlans.LockCompany(db);
   await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"Employees\" WHERE \"Id\"={id} FOR UPDATE");
   var member=await db.Employees.SingleOrDefaultAsync(x=>x.Id==id)??throw new ApiError(404,"Profissional não encontrado.");
   if(member.Version!=input.Version)throw new ApiError(409,"A equipe mudou. Atualize a lista.");
   if(member.Administrator&&!await db.Employees.AnyAsync(x=>x.Id!=id&&x.Administrator&&x.User.Active))
    throw new ApiError(409,"A empresa precisa manter pelo menos um administrador.");
   member.Administrator=false;
   member.Enabled=false;
   member.Version=Guid.NewGuid();
   RecordAudit.Add(db,actor,clock.GetUtcNow(),id,"Vínculo encerrado","Agenda e permissão administrativa");
   await db.SaveChangesAsync();
   await tx.CommitAsync();
   return Results.NoContent();
  }).RequireAuthorization(p=>p.RequireRole(Roles.Owner));
 }
}
