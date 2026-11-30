using Microsoft.EntityFrameworkCore;

namespace Orbe.Server;

internal static class SubscriptionWorkspace
{
 internal sealed record CompanyChoice(int Id,string Name);

 internal static Task<BusinessSettings?> Find(OrbeDb db,string userId,string plan)=>
  db.Settings.IgnoreQueryFilters().SingleOrDefaultAsync(x=>x.TrialOwnerId==userId&&x.TrialPlan==plan);

 private static IQueryable<BusinessSettings> ManagedCompanies(OrbeDb db,string userId)=>
  db.Settings.IgnoreQueryFilters().Where(x=>x.Id!=1&&x.TrialPlan==null&&x.ComplimentaryOwnerId==null&&
   db.Employees.IgnoreQueryFilters().Any(e=>e.BusinessId==x.Id&&e.UserId==userId&&e.Administrator));

 internal static async Task<CompanyChoice[]> CompanyChoices(OrbeDb db,string userId)
 {
  var existing=await Find(db,userId,"business");
  if(existing is not null)return [new(existing.Id,existing.Name)];
  return await ManagedCompanies(db,userId).OrderBy(x=>x.Name).ThenBy(x=>x.Id).Select(x=>new CompanyChoice(x.Id,x.Name)).ToArrayAsync();
 }

 // The caller holds the user-row lock in a transaction shared with the checkout binding.
 internal static async Task<BusinessSettings> GetOrCreate(OrbeDb db,AppUser user,string plan,string? companyName,DateTimeOffset now,int? companyId=null)
 {
  var company=plan=="business";
  if(!company&&companyId is not null)throw new ApiError(400,"Selecione uma empresa somente para o Orbe Empresas.");
  var existing=await Find(db,user.Id,plan);
  if(existing is not null)
  {
   if(companyId is not null&&companyId!=existing.Id)throw new ApiError(409,"Este plano já está vinculado a outro espaço da conta.");
   return existing;
  }
  if(company)
  {
   var managed=ManagedCompanies(db,user.Id);
   if(companyId is null)
   {
    var options=await managed.Select(x=>x.Id).Take(2).ToArrayAsync();
    if(options.Length>1)throw new ApiError(400,"Selecione a empresa que vai receber a assinatura.");
    if(options.Length==1&&string.IsNullOrWhiteSpace(companyName))companyId=options[0];
    else if(options.Length==1)throw new ApiError(409,"Confirme a empresa já cadastrada antes de vincular a assinatura.");
   }
   if(companyId is {} targetId)
   {
    if(!await managed.AnyAsync(x=>x.Id==targetId))throw new ApiError(403,"Você não pode vincular a assinatura a esta empresa.");
    await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"Settings\" WHERE \"Id\"={targetId} FOR UPDATE");
    var target=await managed.SingleOrDefaultAsync(x=>x.Id==targetId)
     ??throw new ApiError(409,"A empresa mudou. Atualize a página e selecione novamente.");
    target.TrialPlan=plan;
    target.TrialOwnerId=user.Id;
    target.TrialUntil=now;
    target.AgendaLimit=5;
    target.Version=Guid.NewGuid();
    var previousBusiness=db.BusinessId;
    try
    {
     db.BusinessId=target.Id;
     db.RecordAudits.Add(new(){RecordId=target.Id.ToString(),ActorId=user.Id,Action="Assinatura vinculada à empresa",
      Fields="Plano e limite de agendas",OccurredAt=now});
     await db.SaveChangesAsync();
    }
    finally{db.BusinessId=previousBusiness;}
    return target;
   }
  }
  var name=company?companyName?.Trim():user.FullName.Trim();
  if(string.IsNullOrWhiteSpace(name)||name.Length>150)throw new ApiError(400,"Informe um nome válido para o espaço.");
  var workspace=new BusinessSettings{Id=0,Name=name,Slug="espaco-"+Guid.NewGuid().ToString("N"),ImportCompleted=true,
   ListedInDirectory=false,TrialPlan=plan,TrialOwnerId=user.Id,TrialUntil=now,AgendaLimit=company?5:1};
  db.Settings.Add(workspace);
  await db.SaveChangesAsync();
  var previousScope=db.BusinessId;
  db.BusinessId=workspace.Id;
  try
  {
   db.Employees.Add(new Employee{UserId=user.Id,DisplayName=user.FullName,Administrator=true,Enabled=!company,AcceptsOnlineBookings=!company});
   await db.SaveChangesAsync();
  }
  finally{db.BusinessId=previousScope;}
  return workspace;
 }
}
