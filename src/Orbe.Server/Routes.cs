using Microsoft.AspNetCore.Mvc;
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Orbe.Server;
public sealed record EmployeeInput(string UserName,string Email,string FullName,string Password);
public sealed record EmployeeChange(Guid Version,string DisplayName,bool Enabled,string[]? Services=null);
public sealed record ServiceInput(string Name,int DurationMinutes,long PriceCents,bool Enabled,Guid? Version,bool? PriceFrom=null,string? CategoryId=null);
public sealed record PolicyInput(Guid Version,string Name,bool ImportCompleted,bool PublicBookingOpen,int SlotMinutes,int LeadMinutes,int HorizonDays,int CancellationHours,string TimeZoneId);
public sealed record OnlineBookingInput(bool Enabled);
public sealed record ProfessionalBookingRulesInput(Guid Version,bool Enabled,int AppointmentGapMinutes,int? CancellationNoticeHours,int? RescheduleNoticeHours);
public sealed record ResetStaffInput(string Password);

public static class Routes
{
 private static void Text(string? value,int max,string label){if(string.IsNullOrWhiteSpace(value)||value.Length>max)throw new ApiError(400,$"Confira {label}.");}
 private static object BookingResponse(ScheduleItem row)=>new
 {
  row.BusinessId,row.SeriesId,row.RecordedAt,row.ClientReservedAt,row.PriceFrom,row.AutoReceiptSuppressed,row.Id,
  row.EmployeeId,row.ClientId,row.ClientCardId,row.ServiceId,row.Title,row.Kind,row.Status,row.Start,row.End,row.LegacyClient,
  row.ExpectedCents,row.DurationMinutes,row.Version
 };
 public static void MapOrbe(this WebApplication app)
 {
  var api=app.MapGroup("/api/v1");
  api.MapGet("/public/info",async(OrbeDb db,IEmailDelivery email,IConfiguration config,TimeProvider clock)=>{var s=await db.Settings.SingleAsync();return Results.Ok(new{s.Name,PublicBookingOpen=await TrialPlans.ReservationsOpen(db,s,clock.GetUtcNow()),s.TimeZoneId,s.CancellationHours,s.HorizonDays,companyClientsAvailable=Businesses.SupportsCompanyClients(s),emailReady=email.Ready,testMode=config.GetValue<bool>("Preview:AllowUnverifiedClients")});});
  api.MapGet("/public/services",async(string? employeeId,OrbeDb db)=>{
   if(employeeId is null)return Results.Ok(await db.Services.Where(x=>x.Enabled).OrderBy(x=>x.Name).Select(x=>new{x.Id,x.Name,x.DurationMinutes,x.PriceCents,x.PriceFrom}).ToArrayAsync());
   return Results.Ok(await (from link in db.EmployeeServices join service in db.Services on link.ServiceId equals service.Id join person in db.Employees on link.EmployeeId equals person.Id where person.Id==employeeId&&person.Enabled&&person.AcceptsOnlineBookings&&person.User.Active&&(link.Enabled??service.Enabled) orderby link.Name??service.Name select new{service.Id,link.CategoryId,CategoryName=db.Categories.Where(c=>c.Id==link.CategoryId).Select(c=>c.Name).FirstOrDefault(),Name=link.Name??service.Name,DurationMinutes=link.DurationMinutes??service.DurationMinutes,PriceCents=link.PriceCents??service.PriceCents,PriceFrom=link.PriceFrom??service.PriceFrom}).ToArrayAsync());
  });
  api.MapGet("/public/employees",async(string? serviceId,OrbeDb db)=>Results.Ok(await db.Employees.Where(x=>x.Enabled&&x.AcceptsOnlineBookings&&x.User.Active&&(serviceId==null||db.EmployeeServices.Any(e=>e.EmployeeId==x.Id&&e.ServiceId==serviceId))).OrderBy(x=>x.DisplayName).Select(x=>new{x.Id,x.DisplayName}).ToArrayAsync()));
  api.MapGet("/public/availability",async(string employeeId,string serviceId,DateOnly from,int? days,Scheduling scheduling)=>Results.Ok(await scheduling.AvailabilityFor(employeeId,serviceId,from,days??1)));
  var team=api.MapGroup("/team").RequireAuthorization(p=>p.RequireRole(Roles.Owner,Roles.Staff));
  team.MapProfessionalServices();
  team.MapClientCards();
  team.MapRecurring();
  team.MapBlockBatches();
  team.MapBirthdays();
  team.MapGet("/employees",async(Actor actor,OrbeDb db)=>Results.Ok(await db.Employees.Where(x=>actor.Owner||x.UserId==actor.Id).OrderBy(x=>x.DisplayName).Select(x=>new{x.Id,x.DisplayName,x.Enabled,x.Version}).ToArrayAsync()));
  team.MapPut("/online-booking",async(string? employeeId,OnlineBookingInput input,Actor actor,OrbeDb db)=>{
   var id=await actor.Employee(employeeId);
   await using var tx=await db.Database.BeginTransactionAsync();
   await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"Employees\" WHERE \"Id\"={id} FOR UPDATE");
   var employee=await db.Employees.SingleAsync(x=>x.Id==id);
   employee.AcceptsOnlineBookings=input.Enabled;
   employee.Version=Guid.NewGuid();
   await db.SaveChangesAsync();await tx.CommitAsync();
   return Results.Ok(new{employee.AcceptsOnlineBookings,employee.Version});
  });
  team.MapGet("/booking-rules",async(string? employeeId,Actor actor,OrbeDb db)=>{
   var id=await actor.Employee(employeeId,true);
   return await db.Employees.Where(x=>x.Id==id).Select(x=>new{x.AcceptsOnlineBookings,x.AppointmentGapMinutes,x.CancellationNoticeHours,x.RescheduleNoticeHours,x.Version}).SingleAsync();
  });
  team.MapPut("/booking-rules",async(string? employeeId,ProfessionalBookingRulesInput input,Actor actor,OrbeDb db,TimeProvider clock)=>{
   var id=await actor.Employee(employeeId,true);
   if(input.AppointmentGapMinutes is <0 or >1440||input.CancellationNoticeHours is <0 or >8760||input.RescheduleNoticeHours is <0 or >8760)
    throw new ApiError(400,"Informe uma pausa de até 24 horas e prazos em horas entre 0 e 8760.");
   await using var tx=await db.Database.BeginTransactionAsync();
   await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"Employees\" WHERE \"Id\"={id} FOR UPDATE");
   var employee=await db.Employees.SingleAsync(x=>x.Id==id);
   if(employee.Version!=input.Version)throw new ApiError(409,"As regras da agenda mudaram. Abra a tela novamente.");
   employee.AcceptsOnlineBookings=input.Enabled;
   employee.AppointmentGapMinutes=input.AppointmentGapMinutes;
   employee.CancellationNoticeHours=input.CancellationNoticeHours;
   employee.RescheduleNoticeHours=input.RescheduleNoticeHours;
   employee.Version=Guid.NewGuid();
   RecordAudit.Add(db,actor,clock.GetUtcNow(),id,"Regras da agenda alteradas","Disponibilidade, pausa e prazos de cancelamento e remarcação");
   await db.SaveChangesAsync();
   await tx.CommitAsync();
   return Results.Ok(new{employee.AcceptsOnlineBookings,employee.AppointmentGapMinutes,employee.CancellationNoticeHours,employee.RescheduleNoticeHours,employee.Version});
  });
  team.MapGet("/hours",async(string? employeeId,Scheduling s)=>Results.Ok(await s.ReadHours(employeeId)));
  team.MapPut("/hours",async(string? employeeId,HoursInput input,Scheduling s)=>{await s.SaveHours(employeeId,input);return Results.Ok(await s.ReadHours(employeeId));});
  team.MapPost("/blocks",async(BlockInput input,Scheduling s)=>Results.Ok(await s.Block(input)));
  team.MapPut("/blocks/{id}",async(string id,BlockInput input,Scheduling s)=>Results.Ok(await s.EditBlock(id,input)));
  team.MapGet("/appointments/suggestion",async(string? employeeId,int durationMinutes,DateOnly? from,Scheduling scheduling)=>
   Results.Ok(new{slot=await scheduling.SuggestManualAppointment(employeeId,durationMinutes,from)}));
  team.MapGet("/appointments/{id}",async(string id,Scheduling scheduling)=>Results.Ok(await scheduling.Accessible(id,true)));
  team.MapPost("/appointments/{id}/transfer",async(string id,TransferAppointmentInput input,Scheduling scheduling)=>
   Results.Ok(await scheduling.Transfer(id,input))).RequireAuthorization(p=>p.RequireRole(Roles.Owner));
  team.MapPost("/appointments/{id}/reschedule",async(string id,MoveInput input,Scheduling scheduling)=>
   Results.Ok(await scheduling.RescheduleByTeam(id,input))).RequireAuthorization(p=>p.RequireRole(Roles.Owner))
   .WithMetadata(new AvailableAfterExpiration());
  team.MapGet("/appointments",async(string? employeeId,DateTimeOffset? from,DateTimeOffset? until,int? offset,Actor actor,OrbeDb db)=>
  {
   var id=actor.Owner?employeeId:await actor.Employee(employeeId);var skip=Math.Max(0,offset??0);
   var query=db.Appointments.AsNoTracking().Where(x=>id==null||x.EmployeeId==id);
   if(from is not null)query=query.Where(x=>x.End>from);if(until is not null)query=query.Where(x=>x.Start<until);
   return Results.Ok(await query.OrderBy(x=>x.Start).ThenBy(x=>x.Id).Skip(skip).Take(200).Select(x=>new{x.Id,x.EmployeeId,x.ClientId,x.ClientCardId,x.ServiceId,x.Title,x.Kind,x.Status,x.Start,x.End,x.LegacyClient,x.ManualClientPhone,x.Notes,x.ExpectedCents,x.PriceFrom,x.DurationMinutes,x.Version,receiptId=db.Entries.Where(e=>e.AppointmentId==x.Id&&e.Kind=="Receita").OrderBy(e=>e.Id).Select(e=>e.Id).FirstOrDefault(),clientName=x.ClientId==null?x.LegacyClient:db.Users.Where(u=>u.Id==x.ClientId).Select(u=>u.FullName).FirstOrDefault(),clientPhone=db.Users.Where(u=>u.Id==x.ClientId).Select(u=>u.PhoneNumber).FirstOrDefault()}).ToArrayAsync());
  });
  team.MapPost("/appointments",async(TeamAppointmentInput input,Actor actor,OrbeDb db,TimeProvider clock,Scheduling scheduling)=>
  {
   var id=await actor.Employee(input.EmployeeId);Text(input.Title,200,"o título");
   if(input.End<=input.Start||input.End-input.Start>TimeSpan.FromDays(1)||input.ExpectedCents<0||input.Notes?.Length>2000||input.LegacyClient?.Length>150)throw new ApiError(400,"Confira o período e os valores do agendamento.");
   if(input.Id is not null&&!Guid.TryParse(input.Id,out _))throw new ApiError(400,"Identificador de confirmação inválido.");
   var phone=Scheduling.AppointmentPhone(input.ManualClientPhone,input.LegacyClient,input.ClientId is not null||input.ClientCardId is not null);
   if(input.ClientId is not null&&!await db.UserRoles.Join(db.Roles,x=>x.RoleId,x=>x.Id,(u,r)=>new{u.UserId,r.Name}).AnyAsync(x=>x.UserId==input.ClientId&&x.Name==Roles.Client))throw new ApiError(400,"Cliente inválido.");
   await using var tx=await db.Database.BeginTransactionAsync();await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"Employees\" WHERE \"Id\"={id} FOR UPDATE");
   var card=await ClientCardRoutes.ForAppointment(db,id,input.ClientId,input.ClientCardId,actor.Id,clock.GetUtcNow());
   var clientId=card?.ClientId??input.ClientId;
   if(input.Id is not null&&await db.Appointments.SingleOrDefaultAsync(x=>x.Id==input.Id) is {} prior)
   {if(prior.EmployeeId!=id||prior.Title!=input.Title.Trim()||prior.Start!=input.Start||prior.End!=input.End||prior.ClientId!=clientId||prior.ClientCardId!=card?.Id||prior.ServiceId!=input.ServiceId||prior.LegacyClient!=input.LegacyClient||prior.ManualClientPhone!=phone||prior.Notes!=input.Notes||prior.ExpectedCents!=input.ExpectedCents||prior.PriceFrom!=(input.PriceFrom??false)||prior.Kind!="Atendimento"||prior.Status!="Confirmed")throw new ApiError(409,"Esta confirmação já foi usada para outro agendamento.");return Results.Ok(prior);}
   await scheduling.RequireActiveAppointmentService(id,input.ServiceId);
   var gap=await scheduling.AppointmentGap(id);
   if(await scheduling.HasAppointmentConflict(id,input.Start.ToUniversalTime(),input.End.ToUniversalTime(),gap))
    throw new ApiError(409,"O horário já está ocupado ou coincide com a pausa entre atendimentos.");
   var item=new ScheduleItem{RecordedAt=clock.GetUtcNow(),EmployeeId=id,Title=input.Title.Trim(),Start=input.Start.ToUniversalTime(),End=input.End.ToUniversalTime(),ClientId=clientId,ClientCardId=card?.Id,ServiceId=input.ServiceId,LegacyClient=input.LegacyClient,ManualClientPhone=phone,Notes=input.Notes,ExpectedCents=input.ExpectedCents,PriceFrom=input.PriceFrom??false,DurationMinutes=(int)(input.End-input.Start).TotalMinutes};
   if(input.Id is not null)item.Id=input.Id;
   db.Appointments.Add(item);
   RecordAudit.Add(db,actor,clock.GetUtcNow(),item.Id,"Agendamento manual criado","Profissional, cliente, serviço, horário e valor");
   await db.SaveChangesAsync();await tx.CommitAsync();return Results.Ok(item);
  });
  team.MapPut("/appointments/{id}",async(string id,TeamAppointmentInput input,Actor actor,OrbeDb db,Scheduling s,TimeProvider clock)=>
  {
   input=input with{Start=input.Start.ToUniversalTime(),End=input.End.ToUniversalTime()};
   var item=await s.Accessible(id,true);Text(input.Title,200,"o título");
   if(item.Kind!="Atendimento"||item.Status is not ("Confirmed" or "Pending")||item.EmployeeId!=await actor.Employee(input.EmployeeId,true)||input.End<=input.Start||input.End-input.Start>TimeSpan.FromDays(1)||input.ExpectedCents<0||input.Version!=item.Version||input.ClientId!=item.ClientId)throw new ApiError(409,"Atualize o agendamento antes de editar. Funcionário e conta da cliente são preservados.");
   await using var tx=await db.Database.BeginTransactionAsync();
   if(item.ClientId is not null)await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"AspNetUsers\" WHERE \"Id\"={item.ClientId} FOR UPDATE");
   await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"Employees\" WHERE \"Id\"={item.EmployeeId} FOR UPDATE");await db.Entry(item).ReloadAsync();if(input.Version!=item.Version)throw new ApiError(409,"Agendamento alterado por outra sessão.");
   if(item.Status=="Pending")
   {
    var hours=await s.Hours(item.EmployeeId!);
    if(input.Start<=clock.GetUtcNow()||!Scheduling.Fits(input.Start,input.End,(await s.Settings()).Policy(),hours.Week,hours.Days)||
       await s.HasAppointmentConflict(item.EmployeeId!,input.Start,input.End,await s.AppointmentGap(item.EmployeeId!),id,item.ClientId))
     throw new ApiError(409,"Escolha um horário futuro, livre e dentro da jornada.");
    item.Status="Confirmed";item.RecordedAt=clock.GetUtcNow();
   }
   else if((item.Start!=input.Start||item.End!=input.End)&&
      await s.HasAppointmentConflict(item.EmployeeId!,input.Start,input.End,await s.AppointmentGap(item.EmployeeId!),id,item.ClientId))
    throw new ApiError(409,"O horário já está ocupado ou coincide com a pausa entre atendimentos.");
   var fields=new List<string>();
   if(item.Title!=input.Title.Trim())fields.Add("Título");
   if(item.Start!=input.Start||item.End!=input.End)fields.Add("Horário");
   if(item.Notes!=input.Notes)fields.Add("Observações do atendimento");
   if(item.LegacyClient!=input.LegacyClient)fields.Add("Nome de atendimento");
   if(input.UpdateManualClientPhone)
   {
    var phone=Scheduling.AppointmentPhone(input.ManualClientPhone,input.LegacyClient,item.ClientId is not null||item.ClientCardId is not null);
    if(item.ManualClientPhone!=phone)fields.Add("Telefone do atendimento");
    item.ManualClientPhone=phone;
   }
   if(item.ExpectedCents!=input.ExpectedCents||input.PriceFrom is {} from&&from!=item.PriceFrom)fields.Add("Valor");
   if(item.Start!=input.Start){item.ClientReservedAt??=item.RecordedAt;item.RecordedAt=clock.GetUtcNow();}
   item.Title=input.Title.Trim();item.Start=input.Start.ToUniversalTime();item.End=input.End.ToUniversalTime();item.Notes=input.Notes;item.LegacyClient=input.LegacyClient;item.ExpectedCents=input.ExpectedCents;item.PriceFrom=input.PriceFrom??item.PriceFrom;item.DurationMinutes=(int)(input.End-input.Start).TotalMinutes;item.Version=Guid.NewGuid();
   if(fields.Count>0)RecordAudit.Add(db,actor,clock.GetUtcNow(),id,"Agendamento editado",string.Join(", ",fields));
   await db.SaveChangesAsync();await tx.CommitAsync();return Results.Ok(item);
  });
  api.MapGet("/bookings/mine",async(Actor actor,OrbeDb db,int? offset,string? business,TimeProvider clock)=>{
   if(!actor.Client)throw new ApiError(403,"Acesso para clientes.");
   var rows=await (from a in db.Appointments.IgnoreQueryFilters()
    join b in db.Settings.IgnoreQueryFilters() on a.BusinessId equals b.Id
    join p in db.Employees.IgnoreQueryFilters() on new{a.BusinessId,Id=a.EmployeeId} equals new{p.BusinessId,Id=(string?)p.Id} into professionals
    from p in professionals.DefaultIfEmpty()
    where a.ClientId==actor.Id&&a.Status!="Pending"&&(business==null||b.Slug==business)
    orderby a.Start descending,a.Id
    select new{item=a,b.Slug,b.Name,b.TimeZoneId,b.CancellationHours,employeeName=p==null?null:p.DisplayName,
     professionalPhone=p==null?null:p.User.PhoneNumber,cancelNotice=p==null?null:p.CancellationNoticeHours,
     rescheduleNotice=p==null?null:p.RescheduleNoticeHours})
    .Skip(Math.Max(0,offset??0)).Take(100).ToArrayAsync();
   var now=clock.GetUtcNow();
   return Results.Ok(rows.Select(x=>{
    var upcoming=x.item.Status=="Confirmed"&&now<x.item.Start;
    var cancelUntil=Scheduling.CancellationDeadline(x.item,x.TimeZoneId,x.cancelNotice);
    var rescheduleUntil=x.item.Start.AddHours(-(x.rescheduleNotice??x.CancellationHours));
    return new{x.item.Id,x.item.Title,x.item.Status,x.item.Start,x.item.End,x.item.ExpectedCents,x.item.PriceFrom,x.item.Version,x.item.ServiceId,
     x.item.EmployeeId,x.employeeName,x.professionalPhone,business=x.Slug,businessName=x.Name,x.TimeZoneId,cancelUntil,rescheduleUntil,
     canCancel=upcoming&&now<=cancelUntil,canReschedule=upcoming&&x.item.ServiceId!=null&&now<=rescheduleUntil};
   }));
  }).RequireAuthorization();
  api.MapGet("/bookings/businesses",async(Actor actor,OrbeDb db)=>{
   if(!actor.Client)throw new ApiError(403,"Acesso para clientes.");
   return await db.Settings.IgnoreQueryFilters().Where(b=>db.Appointments.IgnoreQueryFilters().Any(a=>a.BusinessId==b.Id&&a.ClientId==actor.Id&&a.Status!="Pending")).OrderBy(b=>b.Name).Select(b=>new{b.Slug,b.Name}).ToArrayAsync();
  }).RequireAuthorization();
  api.MapPost("/bookings",async(ReservationInput input,HttpContext c,Scheduling s)=>Results.Ok(BookingResponse(await s.Reserve(input,c.Request.Headers["Idempotency-Key"].ToString())))).RequireAuthorization();
  api.MapPost("/bookings/{id}/cancel",async(string id,[FromBody] VersionInput input,Scheduling s)=>{await s.Cancel(id,input);return Results.NoContent();}).RequireAuthorization();
  api.MapPost("/bookings/{id}/move",async(string id,MoveInput input,Scheduling s)=>Results.Ok(BookingResponse(await s.Move(id,input)))).RequireAuthorization();
  api.MapGet("/bookings/{id}/availability",async(string id,DateOnly from,int? days,Scheduling s)=>Results.Ok(await s.AvailabilityForBooking(id,from,days??1))).RequireAuthorization();
  team.MapGet("/appointments/{id}/deletion-preview",async(string id,Scheduling s)=>Results.Ok(await s.DeletionPreview(id)));
  team.MapDelete("/appointments/{id}",async(string id,[FromBody] AppointmentDeleteInput input,Scheduling s)=>{await s.Delete(id,input);return Results.NoContent();});
  team.MapGet("/entries",async(string? employeeId,int? offset,Actor actor,OrbeDb db)=>{var id=actor.Owner?employeeId:await actor.Employee(employeeId);return Results.Ok(await db.Entries.AsNoTracking().Where(x=>id==null||x.EmployeeId==id).OrderBy(x=>x.Date).ThenBy(x=>x.Id).Skip(Math.Max(0,offset??0)).Take(200).ToArrayAsync());});
  team.MapPost("/entries",async(MoneyInput input,Receipts receipts)=>Results.Ok(await receipts.Create(input)))
   .WithMetadata(new AvailableAfterExpiration());
  team.MapPut("/entries/{id}",async(string id,ReceiptChange input,Receipts receipts)=>Results.Ok(await receipts.Edit(id,input)))
   .WithMetadata(new AvailableAfterExpiration());
  team.MapDelete("/entries/{id}",async(string id,[FromBody] VersionInput input,Receipts receipts)=>{await receipts.Delete(id,input);return Results.NoContent();});
  var owner=api.MapGroup("/owner").RequireAuthorization(p=>p.RequireRole(Roles.Owner));
  owner.MapGet("/employees",async(OrbeDb db)=>Results.Ok(await db.Employees.OrderBy(x=>x.DisplayName).Select(x=>new{x.Id,x.UserId,x.DisplayName,x.Enabled,x.Version,userName=x.User.UserName,email=x.User.Email,services=db.EmployeeServices.Where(e=>e.EmployeeId==x.Id).Select(e=>e.ServiceId).ToArray()}).ToArrayAsync()));
  owner.MapPost("/employees",async(EmployeeInput input,Actor actor,UserManager<AppUser> users,OrbeDb db,TimeProvider clock)=>
  {
   Text(input.UserName,64,"o usuário");Text(input.FullName,150,"o nome");if(!new EmailAddressAttribute().IsValid(input.Email))throw new ApiError(400,"Informe um e-mail válido.");
   await using var tx=await db.Database.BeginTransactionAsync();
   await TrialPlans.LockCompany(db);
   await TrialPlans.RequireSeat(db);
   var user=await users.FindByNameAsync(input.UserName);
   if(user is null){user=new(){UserName=input.UserName,Email=input.Email,EmailConfirmed=true,FullName=input.FullName.Trim(),LockoutEnabled=true};AuthService.Check(await users.CreateAsync(user,input.Password));if(db.BusinessId==1)AuthService.Check(await users.AddToRoleAsync(user,Roles.Staff));}
   else if(user.Id!=actor.Id||!actor.Owner)throw new ApiError(400,"Este usuário já existe.");
   if(await db.Employees.AnyAsync(x=>x.UserId==user.Id))throw new ApiError(409,"Usuário já cadastrado como profissional.");
   var row=new Employee{UserId=user.Id,DisplayName=input.FullName.Trim()};db.Employees.Add(row);
   RecordAudit.Add(db,actor,clock.GetUtcNow(),row.Id,"Agenda profissional criada","Nome público e vínculo com conta");
   await db.SaveChangesAsync();await tx.CommitAsync();return Results.Ok(new{row.Id,row.DisplayName,row.Enabled,row.Version});
  });
  owner.MapPut("/employees/{id}",async(string id,EmployeeChange input,Actor actor,OrbeDb db,TimeProvider clock)=>
  {
   Text(input.DisplayName,150,"o nome");if(input.Services is {} requested&&(requested.Length>200||requested.Distinct().Count()!=requested.Length))throw new ApiError(400,"Lista de serviços inválida.");
   await using var tx=await db.Database.BeginTransactionAsync();await TrialPlans.LockCompany(db);await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"Employees\" WHERE \"Id\"={id} FOR UPDATE");
   var employee=await db.Employees.SingleOrDefaultAsync(x=>x.Id==id)??throw new ApiError(404,"Funcionário não encontrado.");if(employee.Version!=input.Version)throw new ApiError(409,"Funcionário alterado. Atualize a lista.");
   if(input.Services is {} ids&&await db.Services.CountAsync(x=>ids.Contains(x.Id))!=ids.Length)throw new ApiError(400,"Serviço inválido.");
   if(input.Enabled&&!employee.Enabled)await TrialPlans.RequireSeat(db);
   var fields=new List<string>();
   if(employee.DisplayName!=input.DisplayName.Trim())fields.Add("Nome público");
   if(employee.Enabled!=input.Enabled)fields.Add("Estado da agenda");
   employee.DisplayName=input.DisplayName.Trim();employee.Enabled=input.Enabled;employee.Version=Guid.NewGuid();
   if(employee.Administrator&&!input.Enabled&&!(await db.Settings.AnyAsync(x=>x.AgendaLimit!=null)))throw new ApiError(409,"O administrador da empresa precisa permanecer ativo.");
   if(input.Services is {} services){var linked=await db.EmployeeServices.Where(x=>x.EmployeeId==id).ToArrayAsync();if(!services.ToHashSet().SetEquals(linked.Select(x=>x.ServiceId)))fields.Add("Serviços");db.EmployeeServices.RemoveRange(linked.Where(x=>!services.Contains(x.ServiceId)));db.EmployeeServices.AddRange(services.Except(linked.Select(x=>x.ServiceId)).Select(s=>new EmployeeService{EmployeeId=id,ServiceId=s}));}
   if(fields.Count>0)RecordAudit.Add(db,actor,clock.GetUtcNow(),id,"Profissional editado",string.Join(", ",fields));
   await db.SaveChangesAsync();await tx.CommitAsync();return Results.Ok(new{employee.Id,employee.Version});
  });
  owner.MapPost("/employees/{id}/password",async(string id,ResetStaffInput input,OrbeDb db,UserManager<AppUser> users)=>{if(db.BusinessId!=1)throw new ApiError(403,"A senha pertence à conta pessoal.");var employee=await db.Employees.SingleOrDefaultAsync(x=>x.Id==id)??throw new ApiError(404,"Funcionário não encontrado.");var user=(await users.FindByIdAsync(employee.UserId))!;if(await users.IsInRoleAsync(user,Roles.Owner)||await db.Employees.IgnoreQueryFilters().AnyAsync(e=>e.UserId==user.Id&&e.BusinessId!=1))throw new ApiError(403,"Use a recuperação de senha da própria conta.");AuthService.Check(await users.ResetPasswordAsync(user,await users.GeneratePasswordResetTokenAsync(user),input.Password));return Results.Ok(new{message="Senha redefinida; sessões anteriores encerradas."});});
  owner.MapGet("/services",async(OrbeDb db)=>Results.Ok(await db.Services.OrderBy(x=>x.Name).ToArrayAsync()));
  owner.MapPost("/services",async(ServiceInput input,OrbeDb db)=>{ValidateService(input);var row=new Service{Name=input.Name.Trim(),DurationMinutes=input.DurationMinutes,PriceCents=input.PriceCents,PriceFrom=input.PriceFrom??false,Enabled=input.Enabled};db.Services.Add(row);await db.SaveChangesAsync();return Results.Ok(row);});
  owner.MapPut("/services/{id}",async(string id,ServiceInput input,OrbeDb db)=>{ValidateService(input);var row=await db.Services.SingleOrDefaultAsync(x=>x.Id==id)??throw new ApiError(404,"Serviço não encontrado.");if(row.Version!=input.Version)throw new ApiError(409,"Serviço alterado. Atualize a lista.");row.Name=input.Name.Trim();row.DurationMinutes=input.DurationMinutes;row.PriceCents=input.PriceCents;row.PriceFrom=input.PriceFrom??row.PriceFrom;row.Enabled=input.Enabled;row.Version=Guid.NewGuid();await db.SaveChangesAsync();return Results.Ok(row);});
  owner.MapGet("/settings",async(OrbeDb db)=>Results.Ok(await db.Settings.SingleAsync()));
  owner.MapPut("/settings",async(PolicyInput input,OrbeDb db,IEmailDelivery email,IConfiguration config)=>
  {
   Text(input.Name,100,"o nome do estabelecimento");var row=await db.Settings.SingleAsync();if(row.Version!=input.Version)throw new ApiError(409,"Configurações alteradas. Atualize.");
   new Orbe.Cloud.Core.BookingPolicy(input.SlotMinutes,input.LeadMinutes,input.HorizonDays,input.CancellationHours,input.TimeZoneId).Validate();
   if(input.PublicBookingOpen)
   {
    if(!email.Ready&&!config.GetValue<bool>("Preview:AllowUnverifiedClients"))throw new ApiError(409,"Configure o envio de e-mails antes de abrir as reservas públicas.");
    if(!input.ImportCompleted||await db.Appointments.AnyAsync(x=>x.EmployeeId==null))throw new ApiError(409,"Conclua a importação e atribua os agendamentos antigos antes de abrir reservas.");
    if(!await (from link in db.EmployeeServices join service in db.Services on link.ServiceId equals service.Id where (link.Enabled??service.Enabled)&&db.Employees.Any(e=>e.Id==link.EmployeeId&&e.Enabled&&e.User.Active)&&db.WeekWindows.Any(w=>w.EmployeeId==link.EmployeeId) select link).AnyAsync())throw new ApiError(409,"Configure ao menos um profissional ativo, serviço e jornada antes de abrir reservas.");
   }
   row.Name=input.Name.Trim();row.ImportCompleted=input.ImportCompleted;row.PublicBookingOpen=input.PublicBookingOpen;row.SlotMinutes=input.SlotMinutes;row.LeadMinutes=input.LeadMinutes;row.HorizonDays=input.HorizonDays;row.CancellationHours=input.CancellationHours;row.TimeZoneId=input.TimeZoneId;row.Version=Guid.NewGuid();await db.SaveChangesAsync();return Results.Ok(row);
  });
 }
 private static void ValidateService(ServiceInput input){Text(input.Name,150,"o nome do serviço");if(input.DurationMinutes is <1 or >1440||input.PriceCents<0)throw new ApiError(400,"Confira duração e preço do serviço.");}
}
