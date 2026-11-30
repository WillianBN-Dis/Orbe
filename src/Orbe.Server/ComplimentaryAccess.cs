using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Orbe.Server;

public sealed record ComplimentaryGrantInput(string Username);
public sealed record ComplimentaryChangeInput(Guid Version,bool Active);
public sealed record ComplimentaryInviteInput(string FullName,string Email);

public static class ComplimentaryAccess
{
 public static void MapComplimentaryAccess(this WebApplication app)
 {
  var grants=app.MapGroup("/api/v1/platform/complimentary-access").RequireAuthorization();
  grants.MapGet("",async(Actor actor,OrbeDb db)=>{
   Businesses.RequirePlatform(actor);
   return await (from settings in db.Settings.IgnoreQueryFilters()
    join user in db.Users on settings.ComplimentaryOwnerId equals user.Id
    orderby user.FullName
    select new{settings.Id,settings.Slug,settings.Version,user.FullName,user.Email,
     Active=settings.ComplimentaryRevokedAt==null}).ToArrayAsync();
  });
  grants.MapPost("",async(ComplimentaryGrantInput input,Actor actor,OrbeDb db,UserManager<AppUser> users,TimeProvider clock)=>{
   Businesses.RequirePlatform(actor);
   var name=input.Username?.Trim();
   if(string.IsNullOrEmpty(name)||name.Length>256)throw new ApiError(400,"Informe o usuário ou e-mail da conta.");
   var user=await users.FindByNameAsync(name)??await users.FindByEmailAsync(name);
   if(user is not {Active:true,EmailConfirmed:true})throw new ApiError(400,"Selecione uma conta ativa e confirmada.");
   await using var tx=await db.Database.BeginTransactionAsync();
   await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"AspNetUsers\" WHERE \"Id\"={user.Id} FOR UPDATE");
   var existing=await db.Settings.IgnoreQueryFilters().SingleOrDefaultAsync(x=>x.ComplimentaryOwnerId==user.Id);
   if(existing is not null)throw new ApiError(409,"Já existe uma concessão para essa conta. Confira a lista.");
   var settings=await CreateWorkspace(db,user);
   RecordAudit.Add(db,actor,clock.GetUtcNow(),settings.Id.ToString(),"Acesso profissional concedido","Concessão gratuita");
   await db.SaveChangesAsync();
   await tx.CommitAsync();
   return Results.Ok(new{settings.Id,settings.Slug,settings.Version});
  });
  grants.MapPost("/invite",async(ComplimentaryInviteInput input,Actor actor,OrbeDb db,UserManager<AppUser> users,
   AuthService auth,IEmailDelivery email,TimeProvider clock)=>{
   Businesses.RequirePlatform(actor);
   var name=input.FullName?.Trim();
   var address=input.Email?.Trim();
   if(string.IsNullOrWhiteSpace(name)||name.Length>150||address?.Length>256||
      !System.Net.Mail.MailAddress.TryCreate(address,out var parsed)||parsed.Address!=address)
    throw new ApiError(400,"Confira o nome e o e-mail do convite.");
   if(!email.Ready)throw new ApiError(503,"O envio de e-mails está indisponível.");
   await using var tx=await db.Database.BeginTransactionAsync();
   await db.Database.ExecuteSqlRawAsync("SELECT 1 FROM \"Settings\" WHERE \"Id\"=1 FOR UPDATE");
   var user=await users.FindByEmailAsync(address);
   if(user is null){
    user=new AppUser{UserName=address,Email=address,FullName=name};
    AuthService.Check(await users.CreateAsync(user));
    AuthService.Check(await users.AddToRoleAsync(user,Roles.Client));
    var settings=await CreateWorkspace(db,user);
    RecordAudit.Add(db,actor,clock.GetUtcNow(),settings.Id.ToString(),"Acesso profissional convidado","Conta e concessão");
    await db.SaveChangesAsync();
   }else if(!user.Active||user.EmailConfirmed||await users.HasPasswordAsync(user)||
      !await db.Settings.IgnoreQueryFilters().AnyAsync(x=>x.ComplimentaryOwnerId==user.Id&&x.ComplimentaryRevokedAt==null))
    throw new ApiError(409,"Esta conta já existe. Para uma conta confirmada, use Conceder acesso gratuito.");
   await tx.CommitAsync();
   var token=await users.GenerateUserTokenAsync(user,TokenOptions.DefaultProvider,"orbe-complimentary-invitation");
   await email.Send(address,"Ative seu acesso profissional gratuito ao Orbe","Crie sua senha: "+auth.Link("ativar-profissional",user.Id,token));
   return Results.NoContent();
  }).RequireRateLimiting("account");
  grants.MapPut("/{id:int}",async(int id,ComplimentaryChangeInput input,Actor actor,OrbeDb db,TimeProvider clock)=>{
   Businesses.RequirePlatform(actor);
   DateTimeOffset? revoked=input.Active?null:clock.GetUtcNow();
   var version=Guid.NewGuid();
   await using var tx=await db.Database.BeginTransactionAsync();
   var changed=await db.Settings.IgnoreQueryFilters().Where(x=>x.Id==id&&x.ComplimentaryOwnerId!=null&&x.Version==input.Version)
    .ExecuteUpdateAsync(change=>change.SetProperty(x=>x.ComplimentaryRevokedAt,revoked).SetProperty(x=>x.Version,version));
   if(changed==0)throw new ApiError(409,"A concessão mudou. Atualize a lista.");
   db.BusinessId=id;
   RecordAudit.Add(db,actor,clock.GetUtcNow(),id.ToString(),input.Active?"Concessão reativada":"Concessão revogada","Estado da concessão");
   await db.SaveChangesAsync();
   await tx.CommitAsync();
   return Results.Ok(new{version,input.Active});
  });
  app.MapPost("/api/v1/complimentary-access/activate",async(TokenInput input,OrbeDb db,UserManager<AppUser> users)=>{
   await using var tx=await db.Database.BeginTransactionAsync();
   var user=await users.FindByIdAsync(input.UserId)??throw new ApiError(400,AuthService.InvalidLink);
   var grant=await db.Settings.IgnoreQueryFilters().SingleOrDefaultAsync(x=>x.ComplimentaryOwnerId==user.Id);
   if(grant is null)throw new ApiError(400,AuthService.InvalidLink);
   await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"Settings\" WHERE \"Id\"={grant.Id} FOR UPDATE");
   await db.Entry(grant).ReloadAsync();
   await db.Entry(user).ReloadAsync();
   if(grant.ComplimentaryRevokedAt is not null||!user.Active||user.EmailConfirmed||await users.HasPasswordAsync(user)||
      !await users.VerifyUserTokenAsync(user,TokenOptions.DefaultProvider,"orbe-complimentary-invitation",input.Token))
    throw new ApiError(400,AuthService.InvalidLink);
   AuthService.Check(await users.AddPasswordAsync(user,input.Password));
   AuthService.Check(await users.ConfirmEmailAsync(user,await users.GenerateEmailConfirmationTokenAsync(user)));
   await tx.CommitAsync();
   return Results.NoContent();
  }).RequireRateLimiting("auth");
 }

 private static async Task<BusinessSettings> CreateWorkspace(OrbeDb db,AppUser user)
 {
  var settings=new BusinessSettings{Id=0,Name=user.FullName,Slug="profissional-"+Guid.NewGuid().ToString("N"),
   ImportCompleted=true,ListedInDirectory=false,ComplimentaryOwnerId=user.Id,AgendaLimit=1};
  db.Settings.Add(settings);
  await db.SaveChangesAsync();
  db.BusinessId=settings.Id;
  db.Employees.Add(new Employee{UserId=user.Id,DisplayName=user.FullName,Administrator=true});
  await db.SaveChangesAsync();
  return settings;
 }
}
