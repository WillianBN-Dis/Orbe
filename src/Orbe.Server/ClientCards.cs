using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;

namespace Orbe.Server;

public sealed class ClientCard : IBusinessRecord
{
 public string Id {get;set;}=Guid.NewGuid().ToString("N");
 public int BusinessId {get;set;}
 public string EmployeeId {get;set;}="";
 public string? ClientId {get;set;}
 public string Name {get;set;}="";
 public string? Phone {get;set;}
 public string? Workplace {get;set;}
 public string? Observations {get;set;}
 public bool Archived {get;set;}
 public string UpdatedBy {get;set;}="";
 public DateTimeOffset UpdatedAt {get;set;}
 public Guid Version {get;set;}=Guid.NewGuid();
}

public sealed record ClientCardInput(string? EmployeeId,string Name,string? Phone,string? Workplace,string? Observations,Guid? Version=null,bool Archived=false);
public sealed record ClientCardLinkRequest(string Email);
public sealed record ClientCardLinkConfirmation(string Token);

public static class ClientCardRoutes
{
 public static void MapClientCards(this RouteGroupBuilder team)
 {
  team.MapGet("/clients",async(string? employeeId,string? q,bool? archived,int? offset,Actor actor,OrbeDb db)=>{
   var person=await actor.Employee(employeeId,true);
   var query=db.ClientCards.AsNoTracking().Where(x=>x.EmployeeId==person&&x.Archived==(archived??false));
   return await Match(query,q).OrderBy(x=>x.Name).ThenBy(x=>x.Id).Skip(Math.Max(0,offset??0)).Take(100)
    .Select(x=>new{x.Id,x.Name,x.Phone,x.Archived}).ToArrayAsync();
  });
  team.MapGet("/client-directory",async(string? q,int? offset,int? limit,bool? archived,bool? includeCards,Actor actor,OrbeDb db)=>{
   if(!Businesses.SupportsCompanyClients(await db.Settings.AsNoTracking().SingleAsync()))
    throw new ApiError(403,"A lista de clientes da empresa está disponível em espaços de empresa.");
   var text=q?.Trim()??"";
   if(text.Length==1||text.Length==0&&offset is null)throw new ApiError(400,"Digite pelo menos dois caracteres para buscar.");
   var includeEditableCards=includeCards==true&&actor.Owner;
   var editable=db.Employees.Where(_=>includeEditableCards);
   var directory=from card in db.ClientCards.AsNoTracking()
    where card.Archived==(archived??false)
    join employee in editable on card.EmployeeId equals employee.Id into matches
    from employee in matches.DefaultIfEmpty()
    select new{card.Name,phoneEnding=card.Phone!=null&&card.Phone.Length>=4?card.Phone.Substring(card.Phone.Length-4):null,
     cardId=employee==null?null:card.Id,professionalName=employee==null?null:employee.DisplayName};
   if(text.Length>0)
   {
    var term=SearchPattern(text);
    directory=directory.Where(x=>EF.Functions.ILike(x.Name,term)||x.phoneEnding!=null&&EF.Functions.ILike(x.phoneEnding,term));
   }
   var page=directory.Distinct().OrderBy(x=>x.Name).ThenBy(x=>x.phoneEnding).ThenBy(x=>x.cardId)
    .Skip(Math.Max(0,offset??0)).Take(Math.Clamp(limit??50,1,50));
   return includeEditableCards?Results.Ok(await page.ToArrayAsync()):
    Results.Ok(await page.Select(x=>new{x.Name,x.phoneEnding}).ToArrayAsync());
  });
  team.MapGet("/clients/{id}",async(string id,Actor actor,OrbeDb db)=>{
   var card=await Accessible(db,actor,id);
   var history=await db.Appointments.AsNoTracking()
    .Where(x=>x.EmployeeId==card.EmployeeId&&(x.ClientCardId==card.Id||card.ClientId!=null&&x.ClientId==card.ClientId))
    .OrderByDescending(x=>x.Start).Take(100).Select(x=>new{x.Id,x.Start,x.Title,x.Status}).ToArrayAsync();
   var accountContact=card.ClientId is null?null:await db.Users.Where(x=>x.Id==card.ClientId&&x.Active&&x.EmailConfirmed)
    .Select(x=>new{Name=x.FullName,Phone=x.PhoneNumber}).SingleOrDefaultAsync();
   return Results.Ok(new{card,history,accountContact});
  });
  team.MapPost("/clients",async(ClientCardInput input,Actor actor,OrbeDb db,TimeProvider clock)=>{
   var card=new ClientCard{EmployeeId=await actor.Employee(input.EmployeeId)};
   Apply(card,input,actor,clock);
   db.ClientCards.Add(card);
   RecordAudit.Add(db,actor,card.UpdatedAt,card.Id,"Ficha criada","Nome, telefone, local de trabalho, observações");
   await db.SaveChangesAsync();
   return Results.Ok(card);
  });
  team.MapPut("/clients/{id}",async(string id,ClientCardInput input,Actor actor,OrbeDb db,TimeProvider clock)=>{
   var card=await Accessible(db,actor,id);
   if(card.Version!=input.Version)throw new ApiError(409,"A ficha mudou. Atualize antes de salvar.");
   var previous=new[]{card.Name,card.Phone,card.Workplace,card.Observations,card.Archived.ToString()};
   Apply(card,input,actor,clock);
   var current=new[]{card.Name,card.Phone,card.Workplace,card.Observations,card.Archived.ToString()};
   var fields=new[]{"Nome","Telefone","Local de trabalho","Observações","Arquivamento"};
   var changes=fields.Where((_,index)=>previous[index]!=current[index]).ToArray();
   if(changes.Length>0)RecordAudit.Add(db,actor,card.UpdatedAt,id,"Ficha editada",string.Join(", ",changes));
   await db.SaveChangesAsync();
   return Results.Ok(card);
  });
  team.MapPost("/clients/{id}/link",async(string id,ClientCardLinkRequest input,Actor actor,OrbeDb db,
   UserManager<AppUser> users,AuthService auth,IEmailDelivery email)=>{
   var card=await Accessible(db,actor,id);
   if(card.ClientId is not null||card.Archived)throw new ApiError(409,"A ficha já foi vinculada ou está arquivada.");
   var address=input.Email?.Trim();
   if(string.IsNullOrEmpty(address)||address.Length>256)throw new ApiError(400,"Informe o e-mail da conta Orbe da cliente.");
   var client=await users.FindByEmailAsync(address);
   if(client is {Active:true,EmailConfirmed:true}&&await users.IsInRoleAsync(client,Roles.Client)){
    var token=await users.GenerateUserTokenAsync(client,TokenOptions.DefaultProvider,LinkPurpose(card));
    var link=auth.Link("vincular-ficha",client.Id,token)+"&ficha="+card.Id+"&empresa="+card.BusinessId;
    await email.Send(client.Email!,"Vincule sua ficha no Orbe","Entre na sua conta Orbe para confirmar o vínculo com a ficha de atendimento: "+link);
   }
   return Results.NoContent();
  }).RequireRateLimiting("account");
 }

 public static void MapClientCardConfirmation(this WebApplication app)
 {
  app.MapPost("/api/v1/client-card-link/{businessId:int}/{id}",async(int businessId,string id,ClientCardLinkConfirmation input,
   Actor actor,OrbeDb db,UserManager<AppUser> users,TimeProvider clock)=>{
   if(!actor.Client)throw new ApiError(403,"Entre com a conta da cliente convidada.");
   var client=await users.FindByIdAsync(actor.Id);
   if(client is not {Active:true,EmailConfirmed:true}||string.IsNullOrWhiteSpace(input.Token)||input.Token.Length>2048)
    throw new ApiError(400,AuthService.InvalidLink);
   db.BusinessId=businessId;
   var card=await db.ClientCards.SingleOrDefaultAsync(x=>x.Id==id);
   if(card is null||card.Archived||card.ClientId is not null||
      !await users.VerifyUserTokenAsync(client,TokenOptions.DefaultProvider,LinkPurpose(card),input.Token))
    throw new ApiError(400,AuthService.InvalidLink);
   await using var tx=await db.Database.BeginTransactionAsync();
   await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"Employees\" WHERE \"Id\"={card.EmployeeId} FOR UPDATE");
   if(await db.ClientCards.AnyAsync(x=>x.EmployeeId==card.EmployeeId&&x.ClientId==client.Id))
    throw new ApiError(409,"Já existe uma ficha vinculada a esta conta nesta agenda.");
   var version=Guid.NewGuid();
   var changed=await db.ClientCards.Where(x=>x.Id==id&&x.ClientId==null&&x.Version==card.Version&&!x.Archived)
    .ExecuteUpdateAsync(set=>set.SetProperty(x=>x.ClientId,client.Id).SetProperty(x=>x.Version,version)
     .SetProperty(x=>x.UpdatedBy,client.Id).SetProperty(x=>x.UpdatedAt,clock.GetUtcNow()));
   if(changed==0)throw new ApiError(409,"A ficha mudou. Solicite outro link.");
   await db.Appointments.Where(x=>x.ClientCardId==id&&x.EmployeeId==card.EmployeeId&&x.ClientId==null)
    .ExecuteUpdateAsync(set=>set.SetProperty(x=>x.ClientId,client.Id).SetProperty(x=>x.Version,Guid.NewGuid()));
   RecordAudit.Add(db,actor,clock.GetUtcNow(),id,"Ficha vinculada","Conta da cliente");
   await db.SaveChangesAsync();
   await tx.CommitAsync();
   return Results.NoContent();
  }).RequireAuthorization().RequireRateLimiting("account");
 }

 private static string LinkPurpose(ClientCard card)=>$"client-card:{card.BusinessId}:{card.Id}:{card.Version:N}";

 private static IQueryable<ClientCard> Match(IQueryable<ClientCard> query,string? q)
 {
  if(string.IsNullOrWhiteSpace(q))return query;
  var term=SearchPattern(q);
  return query.Where(x=>EF.Functions.ILike(x.Name,term)||x.Phone!=null&&EF.Functions.ILike(x.Phone,term));
 }

 private static string SearchPattern(string q)
 {
  if(q.Length>150)throw new ApiError(400,"Busca muito longa.");
  return "%"+q.Trim().Replace("\\","\\\\").Replace("%","\\%").Replace("_","\\_")+"%";
 }

 private static void Apply(ClientCard card,ClientCardInput input,Actor actor,TimeProvider clock)
 {
  if(string.IsNullOrWhiteSpace(input.Name)||input.Name.Length>150||input.Phone?.Length>40||input.Workplace?.Length>150||input.Observations?.Length>2000)
   throw new ApiError(400,"Confira o nome e o tamanho dos dados da ficha.");
  card.Name=input.Name.Trim();
  card.Phone=Clean(input.Phone);
  card.Workplace=Clean(input.Workplace);
  card.Observations=Clean(input.Observations);
  card.Archived=input.Archived;
  card.UpdatedBy=actor.Id;
  card.UpdatedAt=clock.GetUtcNow();
  card.Version=Guid.NewGuid();
 }

 private static string? Clean(string? input)=>string.IsNullOrWhiteSpace(input)?null:input.Trim();

 private static async Task<ClientCard> Accessible(OrbeDb db,Actor actor,string id)
 {
  var card=await db.ClientCards.SingleOrDefaultAsync(x=>x.Id==id)??throw new ApiError(404,"Ficha não encontrada.");
  await actor.Employee(card.EmployeeId,true);
  return card;
 }

 internal static async Task<ClientCard?> ForAppointment(OrbeDb db,string employeeId,string? clientId,string? cardId,string actorId,DateTimeOffset now)
 {
  if(cardId is not null)
  {
   var card=await db.ClientCards.SingleOrDefaultAsync(x=>x.Id==cardId&&x.EmployeeId==employeeId&&!x.Archived)
    ??throw new ApiError(404,"Ficha indisponível para esta agenda.");
   if(clientId is not null&&clientId!=card.ClientId)throw new ApiError(400,"A ficha e a conta da cliente precisam corresponder.");
   return card;
  }
  if(clientId is null)return null;
  var existing=await db.ClientCards.SingleOrDefaultAsync(x=>x.EmployeeId==employeeId&&x.ClientId==clientId);
  if(existing is not null)return existing;
  var client=await db.Users.SingleAsync(x=>x.Id==clientId);
  var created=new ClientCard{EmployeeId=employeeId,ClientId=clientId,Name=client.FullName,Phone=client.PhoneNumber,UpdatedBy=actorId,UpdatedAt=now};
  db.ClientCards.Add(created);
  return created;
 }
}
