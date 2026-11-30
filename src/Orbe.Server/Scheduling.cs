using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Orbe.Cloud.Core;

namespace Orbe.Server;

public sealed record HoursInput(Guid Version,WeeklyWindow[] Weekly,DateSchedule[] Exceptions);
public sealed record ReservationInput(string EmployeeId,string ServiceId,DateTimeOffset Start);
public sealed record MoveInput(DateTimeOffset Start,Guid Version);
public sealed record VersionInput(Guid Version);
public sealed record TransferAppointmentInput(Guid Version,string EmployeeId);
public sealed record BlockInput(string? EmployeeId,string Title,string Kind,DateTimeOffset Start,DateTimeOffset End,string? Notes,Guid? Version=null,string? Id=null);
public sealed record TeamAppointmentInput(string? EmployeeId,string Title,DateTimeOffset Start,DateTimeOffset End,string? ClientId,string? LegacyClient,string? Notes,long ExpectedCents,Guid? Version,string? Id=null,bool? PriceFrom=null,string? ClientCardId=null,string? ServiceId=null,string? ManualClientPhone=null,bool UpdateManualClientPhone=false);
public sealed record MoneyInput(string? EmployeeId,string? AppointmentId,string Description,string Kind,DateOnly Date,long Cents,string? Id=null);
public sealed record AppointmentDeleteInput(Guid Version,string? ImpactVersion=null);

public sealed class Scheduling(OrbeDb db,Actor actor,TimeProvider clock)
{
 private async Task Lock(string employee)=>await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"Employees\" WHERE \"Id\"={employee} FOR UPDATE");
 public async Task<BusinessSettings> Settings()=>await db.Settings.SingleAsync();
 internal static string? AppointmentPhone(string? value,string? name,bool hasClient)
 {
  if(string.IsNullOrWhiteSpace(value))return null;
  var phone=value.Trim();
  if(hasClient||string.IsNullOrWhiteSpace(name)||phone.Length>40||phone.Any(char.IsControl))
   throw new ApiError(400,"Informe um nome e um telefone válidos para o contato avulso.");
  return phone;
 }
 internal async Task RequireActiveAppointmentService(string employee,string? serviceId)
 {
  if(serviceId is not null&&!await (from link in db.EmployeeServices join service in db.Services on link.ServiceId equals service.Id
   where link.EmployeeId==employee&&link.ServiceId==serviceId&&(link.Enabled??service.Enabled) select link).AnyAsync())
   throw new ApiError(400,"Selecione um serviço ativo deste profissional.");
 }
 internal async Task<TimeSpan> AppointmentGap(string employee)=>TimeSpan.FromMinutes(
  await db.Employees.Where(x=>x.Id==employee).Select(x=>x.AppointmentGapMinutes).SingleAsync());
 internal Task<bool> HasAppointmentConflict(string employee,DateTimeOffset start,DateTimeOffset end,TimeSpan gap,string? exclude=null,string? client=null)=>
  db.Appointments.IgnoreQueryFilters().AnyAsync(x=>x.Status=="Confirmed"&&x.Id!=exclude&&
   (x.EmployeeId==employee&&(x.Kind=="Atendimento"?x.Start<end+gap&&x.End>start-gap:x.Start<end&&x.End>start)||
    client!=null&&x.ClientId==client&&x.Start<end&&x.End>start));
 private async Task<OccupiedInterval[]> AppointmentAvailability(string employee,DateTimeOffset start,DateTimeOffset end,string? exclude=null)
 {
  var gap=await AppointmentGap(employee);
  var rows=await db.Appointments.Where(x=>x.EmployeeId==employee&&x.Status=="Confirmed"&&x.Id!=exclude&&x.Start<end+gap&&x.End>start-gap)
   .Select(x=>new{x.Start,x.End,x.Kind}).ToArrayAsync();
  return rows.Select(x=>x.Kind=="Atendimento"?new OccupiedInterval(x.Start-gap,x.End+gap):new OccupiedInterval(x.Start,x.End)).ToArray();
 }
 private static void Version(Guid expected,Guid actual){if(expected!=actual)throw new ApiError(409,"Os dados mudaram. Atualize antes de continuar.");}
 internal async Task<(WeeklyWindow[] Week,DateSchedule[] Days)> Hours(string employee)
 {
  var weekly=await db.WeekWindows.AsNoTracking().Where(x=>x.EmployeeId==employee).ToArrayAsync();
  var days=await db.DayOverrides.AsNoTracking().Where(x=>x.EmployeeId==employee).ToArrayAsync();
  return(weekly.Select(x=>new WeeklyWindow((DayOfWeek)x.Day,new(x.StartMinute,x.EndMinute))).ToArray(),days.Select(x=>new DateSchedule(x.Date,JsonSerializer.Deserialize<WorkingWindow[]>(x.WindowsJson)!)).ToArray());
 }
 public async Task<object> ReadHours(string? employee)
 {
  var id=await actor.Employee(employee,true);var person=await db.Employees.SingleAsync(x=>x.Id==id);var hours=await Hours(id);
  return new{employeeId=id,person.Version,person.AcceptsOnlineBookings,weekly=hours.Week,exceptions=hours.Days};
 }
 internal static bool Fits(DateTimeOffset start,DateTimeOffset end,BookingPolicy policy,WeeklyWindow[] week,DateSchedule[] days)
 {
  var zone=TimeZoneInfo.FindSystemTimeZoneById(policy.TimeZoneId);
  var local=TimeZoneInfo.ConvertTime(start,zone).DateTime;var until=TimeZoneInfo.ConvertTime(end,zone).DateTime;
  var date=DateOnly.FromDateTime(local);var windows=days.SingleOrDefault(x=>x.Date==date)?.Windows??week.Where(x=>x.Day==date.DayOfWeek).Select(x=>x.Window).ToArray();
  return windows.Any(x=>local>=date.ToDateTime(TimeOnly.MinValue).AddMinutes(x.StartMinute)&&until<=date.ToDateTime(TimeOnly.MinValue).AddMinutes(x.EndMinute));
 }
 private static void ValidateHours(HoursInput input)
 {
  if(input.Weekly is null||input.Exceptions is null||input.Weekly.Length>70||input.Exceptions.Length>366)throw new ApiError(400,"Jornada inválida ou extensa demais.");
  if(input.Exceptions.Any(x=>x is null||x.Windows is null||x.Windows.Any(w=>w is null)))throw new ApiError(400,"Jornada especial inválida.");
  if(input.Exceptions.Select(x=>x.Date).Distinct().Count()!=input.Exceptions.Length)throw new ApiError(400,"Há datas especiais repetidas. Mantenha uma configuração por data.");
  foreach(var row in input.Weekly)if(row is null||row.Window is null||!Enum.IsDefined(row.Day))throw new ApiError(400,"Dia da semana ou período inválido.");
  foreach(var group in input.Weekly.GroupBy(x=>x.Day).Select(x=>x.Select(y=>y.Window)).Concat(input.Exceptions.Select(x=>(IEnumerable<WorkingWindow>)x.Windows)))
  {
   var rows=group.OrderBy(x=>x.StartMinute).ToArray();if(rows.Length>10)throw new ApiError(400,"Use até 10 períodos por dia.");
   foreach(var row in rows)row.Validate();for(int i=1;i<rows.Length;i++)if(rows[i].StartMinute<rows[i-1].EndMinute)throw new ApiError(400,"Períodos de trabalho sobrepostos.");
  }
 }
 public async Task SaveHours(string? employee,HoursInput input)
 {
  var id=await actor.Employee(employee,true);ValidateHours(input);
  await using var tx=await db.Database.BeginTransactionAsync();await Lock(id);
  var person=await db.Employees.SingleAsync(x=>x.Id==id);Version(input.Version,person.Version);
  var policy=(await Settings()).Policy();var now=clock.GetUtcNow();
  var future=await db.Appointments.Where(x=>x.EmployeeId==id&&x.Status=="Confirmed"&&x.Kind=="Atendimento"&&x.End>now).ToArrayAsync();
  var previous=await Hours(id);
  var conflicts=future.Where(x=>Fits(x.Start,x.End,policy,previous.Week,previous.Days)&&!Fits(x.Start,x.End,policy,input.Weekly,input.Exceptions)).Select(x=>new{x.Id,x.Title,x.Start,x.End}).ToArray();
  if(conflicts.Length>0){
   var zone=TimeZoneInfo.FindSystemTimeZoneById(policy.TimeZoneId);
   var dates=string.Join(", ",conflicts.Select(x=>TimeZoneInfo.ConvertTime(x.Start,zone).ToString("dd/MM/yyyy")).Distinct().Take(8));
   throw new ApiError(409,"A alteração retiraria o horário de atendimentos confirmados em "+dates+". Ajuste os períodos ou remarque esses atendimentos.",conflicts);
  }
  await db.WeekWindows.Where(x=>x.EmployeeId==id).ExecuteDeleteAsync();await db.DayOverrides.Where(x=>x.EmployeeId==id).ExecuteDeleteAsync();
  db.WeekWindows.AddRange(input.Weekly.Select(x=>new WeekWindow{EmployeeId=id,Day=(int)x.Day,StartMinute=x.Window.StartMinute,EndMinute=x.Window.EndMinute}));
  db.DayOverrides.AddRange(input.Exceptions.Select(x=>new DayOverride{EmployeeId=id,Date=x.Date,WindowsJson=JsonSerializer.Serialize(x.Windows)}));
  person.Version=Guid.NewGuid();await db.SaveChangesAsync();await tx.CommitAsync();
 }
 public async Task<object> AvailabilityFor(string employee,string service,DateOnly from,int days)
 {
  if(days is <1 or >31)throw new ApiError(400,"Consulte até 31 dias por vez.");
  var settings=await Settings();if(!await TrialPlans.ReservationsOpen(db,settings,clock.GetUtcNow()))return new{open=false,days=Array.Empty<object>()};
  var offered=await Offer(employee,service,newReservation:true);var hours=await Hours(employee);
  var start=from.ToDateTime(TimeOnly.MinValue,DateTimeKind.Utc).AddDays(-1);var end=start.AddDays(days+2);
  var busy=await AppointmentAvailability(employee,start,end);
  return new{open=true,days=Enumerable.Range(0,days).Select(i=>new{date=from.AddDays(i),slots=Availability.Calculate(from.AddDays(i),offered.DurationMinutes,settings.Policy(),hours.Week,hours.Days,busy,clock.GetUtcNow())}).ToArray()};
 }
 public async Task<AvailableSlot?> SuggestManualAppointment(string? employee,int durationMinutes,DateOnly? from)
 {
  if(durationMinutes is <1 or >1440)throw new ApiError(400,"Informe uma duração de 1 minuto a 24 horas.");
  var id=await actor.Employee(employee);
  var policy=(await Settings()).Policy() with{LeadMinutes=0};
  var now=clock.GetUtcNow();
  var zone=TimeZoneInfo.FindSystemTimeZoneById(policy.TimeZoneId);
  var today=DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now,zone).DateTime);
  var first=from is {} date&&date>today?date:today;
  var until=today.AddDays(policy.HorizonDays);
  if(first>=until)return null;
  var hours=await Hours(id);
  var start=first.ToDateTime(TimeOnly.MinValue,DateTimeKind.Utc).AddDays(-1);
  var end=until.ToDateTime(TimeOnly.MinValue,DateTimeKind.Utc).AddDays(1);
  var busy=await AppointmentAvailability(id,start,end);
  for(var current=first;current<until;current=current.AddDays(1))
   if(Availability.Calculate(current,durationMinutes,policy,hours.Week,hours.Days,busy,now).FirstOrDefault() is {} slot)
    return slot;
  return null;
 }
 public async Task<object> AvailabilityForBooking(string id,DateOnly from,int days)
 {
  if(days is <1 or >31)throw new ApiError(400,"Consulte até 31 dias por vez.");
  var item=await Accessible(id);if(item.Status!="Confirmed"||item.EmployeeId is null||item.ServiceId is null)throw new ApiError(409,"Este agendamento precisa ser ajustado pela equipe.");
  var settings=await Settings();if(!settings.PublicBookingOpen)return new{open=false,days=Array.Empty<object>()};
  await RequireRescheduleNotice(item,settings);
  await Offer(item.EmployeeId,item.ServiceId);var hours=await Hours(item.EmployeeId);
  var start=from.ToDateTime(TimeOnly.MinValue,DateTimeKind.Utc).AddDays(-1);var end=start.AddDays(days+2);
  var busy=await AppointmentAvailability(item.EmployeeId,start,end,id);
  return new{open=true,days=Enumerable.Range(0,days).Select(i=>new{date=from.AddDays(i),slots=Availability.Calculate(from.AddDays(i),item.DurationMinutes,settings.Policy(),hours.Week,hours.Days,busy,clock.GetUtcNow())}).ToArray()};
 }
 private async Task<Service> Offer(string employee,string service,bool newReservation=false)
 {
  if(!await db.Employees.AnyAsync(x=>x.Id==employee&&x.Enabled&&x.User.Active&&(!newReservation||x.AcceptsOnlineBookings))||!await db.EmployeeServices.AnyAsync(x=>x.EmployeeId==employee&&x.ServiceId==service))throw new ApiError(404,"Profissional ou serviço indisponível.");
  return await (from link in db.EmployeeServices join item in db.Services on link.ServiceId equals item.Id where link.EmployeeId==employee&&item.Id==service&&(link.Enabled??item.Enabled) select new Service{Id=item.Id,Name=link.Name??item.Name,DurationMinutes=link.DurationMinutes??item.DurationMinutes,PriceCents=link.PriceCents??item.PriceCents,PriceFrom=link.PriceFrom??item.PriceFrom,Enabled=true,Version=link.Version}).SingleOrDefaultAsync()??throw new ApiError(404,"Serviço indisponível.");
 }
 private async Task CheckSlot(string employee,Service service,DateTimeOffset start,string? exclude=null)
 {
  var policy=(await Settings()).Policy();var hours=await Hours(employee);var zone=TimeZoneInfo.FindSystemTimeZoneById(policy.TimeZoneId);
  var date=DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(start,zone).DateTime);
  var end=start.AddMinutes(service.DurationMinutes);
  var busy=await AppointmentAvailability(employee,start,end,exclude);
  if(!Availability.Calculate(date,service.DurationMinutes,policy,hours.Week,hours.Days,busy,clock.GetUtcNow()).Any(x=>x.Start==start))throw new ApiError(409,"Este horário não está mais disponível. Escolha outro horário.");
 }
 public async Task<ScheduleItem> Reserve(ReservationInput input,string key)
 {
  if(!actor.Client)throw new ApiError(403,"Entre com sua conta de cliente para reservar pelo site.");
  if(string.IsNullOrWhiteSpace(key)||key.Length>128)throw new ApiError(400,"Identificador de confirmação inválido.");
  var client=actor.Id;var start=input.Start.ToUniversalTime();var hash=Secrets.Hash(JsonSerializer.Serialize(new{input.EmployeeId,input.ServiceId,start}));
  await using var tx=await db.Database.BeginTransactionAsync();
  // The client lock also serializes identical keys sent to different employees.
  await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"AspNetUsers\" WHERE \"Id\"={client} FOR UPDATE");await Lock(input.EmployeeId);
  if(!await db.Employees.AnyAsync(e=>e.Id==input.EmployeeId&&e.Enabled))
   throw new ApiError(404,"Profissional não encontrado nesta empresa.");
  var prior=await db.BookingRequests.SingleOrDefaultAsync(x=>x.UserId==client&&x.Key==key);
  if(prior is not null)
  {if(prior.RequestHash!=hash)throw new ApiError(409,"Esta confirmação já foi usada para outra reserva.");return await db.Appointments.SingleOrDefaultAsync(x=>x.Id==prior.AppointmentId)??throw new ApiError(410,"Esta reserva já foi excluída.");}
  if(!await TrialPlans.ReservationsOpen(db,await Settings(),clock.GetUtcNow()))throw new ApiError(409,"As reservas online ainda não estão abertas.");
  var service=await Offer(input.EmployeeId,input.ServiceId,newReservation:true);await CheckSlot(input.EmployeeId,service,start);
  var end=start.AddMinutes(service.DurationMinutes);
  if(await db.Appointments.IgnoreQueryFilters().AnyAsync(x=>x.ClientId==client&&x.Status=="Confirmed"&&x.Start<end&&x.End>start))throw new ApiError(409,"Você já tem um atendimento neste período.");
  var confirmedAt=clock.GetUtcNow();
  var result=new ScheduleItem{RecordedAt=confirmedAt,ClientReservedAt=confirmedAt,PriceFrom=service.PriceFrom,EmployeeId=input.EmployeeId,ClientId=client,ServiceId=service.Id,Title=service.Name,Start=start,End=end,ExpectedCents=service.PriceCents,DurationMinutes=service.DurationMinutes};
  var card=await ClientCardRoutes.ForAppointment(db,input.EmployeeId,client,null,client,confirmedAt);
  result.ClientCardId=card?.Id;
  db.Appointments.Add(result);db.BookingRequests.Add(new(){UserId=client,Key=key,RequestHash=hash,AppointmentId=result.Id});await db.SaveChangesAsync();await tx.CommitAsync();return result;
 }
 public async Task<ScheduleItem> Accessible(string id,bool teamOnly=false)
 {
  var item=await db.Appointments.SingleOrDefaultAsync(x=>x.Id==id)??throw new ApiError(404,"Agendamento não encontrado.");
  if(actor.Client&&!teamOnly&&item.ClientId==actor.Id){if(item.Status=="Pending")throw new ApiError(404,"Agendamento não encontrado.");}
  else if(actor.Client&&!teamOnly&&!actor.Owner&&!actor.User.IsInRole(Roles.Staff))throw new ApiError(404,"Agendamento não encontrado.");
  else{actor.RequireTeam();if(!actor.Owner)await actor.Employee(item.EmployeeId??"unassigned");}
  return item;
 }
 public async Task Cancel(string id,VersionInput input)
 {
  var item=await Accessible(id);await using var tx=await db.Database.BeginTransactionAsync();
  if(item.EmployeeId is not null)await Lock(item.EmployeeId);await db.Entry(item).ReloadAsync();Version(input.Version,item.Version);
  if(item.Status!="Confirmed")throw new ApiError(409,"Este agendamento já foi cancelado.");
  var now=clock.GetUtcNow();
  if(actor.Client&&item.ClientId==actor.Id)
  {
   var notice=await db.Employees.Where(x=>x.Id==item.EmployeeId).Select(x=>x.CancellationNoticeHours).SingleOrDefaultAsync();
   var deadline=CancellationDeadline(item,(await Settings()).TimeZoneId,notice);
   if(deadline is null||now>deadline||now>=item.Start)
    throw new ApiError(409,"O prazo para cancelar online terminou. Entre em contato com a equipe.");
   db.Notifications.Add(new(){UserId=actor.Id,AppointmentId=item.Id,Kind="Cancellation",OccurrenceStart=item.Start,DeliverAt=now});
   if(item.EmployeeId is not null&&await db.Employees.Where(e=>e.Id==item.EmployeeId).Select(e=>e.UserId).SingleOrDefaultAsync() is {} professional&&professional!=actor.Id)
    db.Notifications.Add(new(){UserId=professional,AppointmentId=item.Id,Kind="Cancellation",OccurrenceStart=item.Start,DeliverAt=now});
  }
  else if(item.ClientId is not null&&item.Start>now)
   db.Notifications.Add(new(){UserId=item.ClientId,AppointmentId=item.Id,Kind="Cancellation",OccurrenceStart=item.Start,DeliverAt=now});
  item.Status="Cancelled";item.Version=Guid.NewGuid();
  RecordAudit.Add(db,actor,now,id,"Agendamento cancelado","Situação do agendamento");
  await db.SaveChangesAsync();await tx.CommitAsync();
 }
 public async Task<ScheduleItem> Transfer(string id,TransferAppointmentInput input)
 {
  actor.RequireOwner();
  var item=await Accessible(id,true);
  var source=item.EmployeeId;
  var target=await actor.Employee(input.EmployeeId);
  if(source is null||source==target)throw new ApiError(400,"Escolha outro profissional ativo.");
  await using var tx=await db.Database.BeginTransactionAsync();
  foreach(var employee in new[]{source,target}.Order(StringComparer.Ordinal))await Lock(employee);
  await db.Entry(item).ReloadAsync();
  Version(input.Version,item.Version);
  var now=clock.GetUtcNow();
  if(item.Start<=now||item.Status!="Confirmed"||item.Kind!="Atendimento")
   throw new ApiError(409,"Somente atendimentos futuros e confirmados podem ser transferidos.");
  if(!await db.Employees.AnyAsync(e=>e.Id==target&&e.Enabled&&e.User.Active))
   throw new ApiError(409,"O profissional de destino está indisponível.");
  var hours=await Hours(target);
  if(!Fits(item.Start,item.End,(await Settings()).Policy(),hours.Week,hours.Days)||
     await HasAppointmentConflict(target,item.Start,item.End,await AppointmentGap(target)))
   throw new ApiError(409,"O horário está ocupado ou fora da jornada do profissional.");
  if(item.ServiceId is not null&&!await db.EmployeeServices.AnyAsync(x=>x.EmployeeId==target&&x.ServiceId==item.ServiceId))
   throw new ApiError(409,"O serviço não faz parte do catálogo do profissional de destino.");
  var card=await ClientCardRoutes.ForAppointment(db,target,item.ClientId,null,actor.Id,now);
  if(item.ClientId is null&&item.ClientCardId is not null&&string.IsNullOrWhiteSpace(item.LegacyClient))
   item.LegacyClient=await db.ClientCards.Where(x=>x.Id==item.ClientCardId).Select(x=>x.Name).SingleOrDefaultAsync();
  item.EmployeeId=target;
  item.ClientCardId=card?.Id;
  item.Version=Guid.NewGuid();
  RecordAudit.Add(db,actor,now,id,"Atendimento transferido","Profissional e ficha");
  await NotifyTeamChange(item,"Transfer",now);
  await db.SaveChangesAsync();
  await tx.CommitAsync();
  return item;
 }
 public async Task<ScheduleItem> RescheduleByTeam(string id,MoveInput input)
 {
  actor.RequireOwner();
  var item=await Accessible(id,true);
  var employee=item.EmployeeId??throw new ApiError(409,"Atribua um profissional ao atendimento.");
  await using var tx=await db.Database.BeginTransactionAsync();
  if(item.ClientId is not null)
   await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"AspNetUsers\" WHERE \"Id\"={item.ClientId} FOR UPDATE");
  await Lock(employee);
  await db.Entry(item).ReloadAsync();
  Version(input.Version,item.Version);
  var now=clock.GetUtcNow();
  var start=input.Start.ToUniversalTime();
  var end=start+(item.End-item.Start);
  if(item.Start<=now||start<=now||item.Status!="Confirmed"||item.Kind!="Atendimento")
   throw new ApiError(409,"Escolha um novo horário para um atendimento futuro e confirmado.");
  if(item.Start==start)return item;
  var hours=await Hours(employee);
  if(!Fits(start,end,(await Settings()).Policy(),hours.Week,hours.Days)||
     await HasAppointmentConflict(employee,start,end,await AppointmentGap(employee),id,item.ClientId))
   throw new ApiError(409,"Escolha um horário livre e dentro da jornada.");
  item.ClientReservedAt??=item.RecordedAt;
  item.Start=start;
  item.End=end;
  item.Version=Guid.NewGuid();
  RecordAudit.Add(db,actor,now,id,"Atendimento remarcado","Início e término");
  await NotifyTeamChange(item,"Reschedule",now);
  await db.SaveChangesAsync();
  await tx.CommitAsync();
  return item;
 }
 private async Task NotifyTeamChange(ScheduleItem item,string kind,DateTimeOffset now)
 {
  if(item.ClientId is not null)
   await db.Database.ExecuteSqlInterpolatedAsync($"""
    INSERT INTO "Notifications" ("Id","UserId","AppointmentId","Kind","OccurrenceStart","DeliverAt")
    VALUES ({Guid.NewGuid()},{item.ClientId},{item.Id},{kind},{item.Start},{now})
    ON CONFLICT ("UserId","AppointmentId","Kind","OccurrenceStart")
    DO UPDATE SET "DeliverAt"=EXCLUDED."DeliverAt","ReadAt"=NULL,"DeletedAt"=NULL
    """);
 }
 internal static DateTimeOffset? CancellationDeadline(ScheduleItem item,string timeZone,int? noticeHours)
 {
  if(noticeHours is {} hours)return item.Start.AddHours(-hours);
  if((item.ClientReservedAt??item.RecordedAt) is not {} confirmation)return null;
  var zone=TimeZoneInfo.FindSystemTimeZoneById(timeZone);
  var date=DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(confirmation,zone).DateTime);
  var startDate=DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(item.Start,zone).DateTime);
  var deadline=confirmation.AddHours(startDate.DayNumber==date.DayNumber+1?2:24);
  return deadline<item.Start?deadline:item.Start;
 }
 private async Task RequireRescheduleNotice(ScheduleItem item,BusinessSettings settings)
 {
  if(!actor.Client||item.ClientId!=actor.Id)return;
  var notice=await db.Employees.Where(x=>x.Id==item.EmployeeId).Select(x=>x.RescheduleNoticeHours).SingleOrDefaultAsync();
  var now=clock.GetUtcNow();
  if(now>=item.Start||now>item.Start.AddHours(-(notice??settings.CancellationHours)))
   throw new ApiError(409,"O prazo para remarcação terminou. Entre em contato com a equipe.");
 }
 public async Task<ScheduleItem> Move(string id,MoveInput input)
 {
  var item=await Accessible(id);if(item.EmployeeId is null||item.ServiceId is null)throw new ApiError(409,"A equipe precisa ajustar este agendamento legado.");
  await using var tx=await db.Database.BeginTransactionAsync();
  if(item.ClientId is not null)await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"AspNetUsers\" WHERE \"Id\"={item.ClientId} FOR UPDATE");
  await Lock(item.EmployeeId);await db.Entry(item).ReloadAsync();Version(input.Version,item.Version);
  if(item.Status!="Confirmed")throw new ApiError(409,"Agendamento cancelado não pode ser remarcado.");
  await RequireRescheduleNotice(item,await Settings());
  var service=await Offer(item.EmployeeId,item.ServiceId);
  // Existing duration and price remain snapshots of the original reservation.
  var snapshot=new Service{Id=service.Id,DurationMinutes=item.DurationMinutes,PriceCents=item.ExpectedCents};
  var start=input.Start.ToUniversalTime();var end=start.AddMinutes(item.DurationMinutes);await CheckSlot(item.EmployeeId,snapshot,start,item.Id);
  if(item.ClientId is not null&&await db.Appointments.IgnoreQueryFilters().AnyAsync(x=>x.Id!=id&&x.ClientId==item.ClientId&&x.Status=="Confirmed"&&x.Start<end&&x.End>start))throw new ApiError(409,"Já existe outro atendimento da cliente neste período.");
  if(item.Start!=start){item.ClientReservedAt??=item.RecordedAt;item.RecordedAt=clock.GetUtcNow();}item.Start=start;item.End=end;item.Version=Guid.NewGuid();await db.SaveChangesAsync();await tx.CommitAsync();return item;
 }
 public async Task<object> DeletionPreview(string id)
 {
  var item=await Accessible(id,true);
  var impact=await DeletionImpact(id);
  return new{item.Title,item.Version,impactVersion=impact.Version,entryCount=impact.Entries.Length,entries=impact.Entries.Take(30),impact.NotificationCount};
 }
 public async Task Delete(string id,AppointmentDeleteInput input)
 {
  var item=await Accessible(id,true);
  await using var tx=await db.Database.BeginTransactionAsync();
  if(item.EmployeeId is not null)await Lock(item.EmployeeId);
  await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"Appointments\" WHERE \"Id\"={id} FOR UPDATE");
  await db.Entry(item).ReloadAsync();
  if(db.Entry(item).State==EntityState.Detached)throw new ApiError(409,"Agendamento excluído por outra sessão. Atualize a agenda.");
  Version(input.Version,item.Version);
  if(input.ImpactVersion is not null&&input.ImpactVersion!=(await DeletionImpact(id)).Version)
   throw new ApiError(409,"Os vínculos do agendamento mudaram. Confira novamente antes de excluir.");
  db.Appointments.Remove(item);
  RecordAudit.Add(db,actor,clock.GetUtcNow(),id,"Agendamento excluído","Agendamento, avisos e financeiro vinculado");
  await db.SaveChangesAsync();await tx.CommitAsync();
 }
 private sealed record RelatedEntry(string Description,DateOnly Date,long Cents,Guid Version);
 private async Task<(RelatedEntry[] Entries,int NotificationCount,string Version)> DeletionImpact(string id)
 {
  var entries=await db.Entries.Where(x=>x.AppointmentId==id).OrderBy(x=>x.Id)
   .Select(x=>new RelatedEntry(x.Description,x.Date,x.Cents,x.Version)).ToArrayAsync();
  var notifications=await db.Notifications.CountAsync(x=>x.AppointmentId==id);
  return (entries,notifications,Secrets.Hash(notifications+":"+string.Join(",",entries.Select(x=>x.Version))));
 }
 public async Task<ScheduleItem> Block(BlockInput input)
 {
  var employee=await actor.Employee(input.EmployeeId);
  if(string.IsNullOrWhiteSpace(input.Title)||input.Title.Length>200||input.Kind is not ("Folga" or "Compromisso" or "Outro")||input.End<=input.Start||input.End-input.Start>TimeSpan.FromDays(366)||input.Notes?.Length>2000)throw new ApiError(400,"Confira o título e o período do bloqueio.");
  if(input.Id is not null&&!Guid.TryParse(input.Id,out _))throw new ApiError(400,"Identificador de confirmação inválido.");
  await using var tx=await db.Database.BeginTransactionAsync();await Lock(employee);
  var start=input.Start.ToUniversalTime();var end=input.End.ToUniversalTime();
  if(input.Id is not null&&await db.Appointments.SingleOrDefaultAsync(x=>x.Id==input.Id) is {} prior)
  {if(prior.EmployeeId!=employee||prior.Kind!=input.Kind||prior.Title!=input.Title.Trim()||prior.Start!=start||prior.End!=end||prior.Notes!=input.Notes||prior.Status!="Confirmed")throw new ApiError(409,"Esta confirmação já foi usada para outro bloqueio.");return prior;}
  var conflicts=await db.Appointments.Where(x=>x.EmployeeId==employee&&x.Status=="Confirmed"&&x.Start<end&&x.End>start).Select(x=>new{x.Id,x.Title,x.Start,x.End}).ToArrayAsync();
  if(conflicts.Length>0)throw new ApiError(409,"Este período já está ocupado. Resolva os agendamentos ou bloqueios existentes primeiro.",conflicts);
  var item=new ScheduleItem{EmployeeId=employee,Title=input.Title.Trim(),Kind=input.Kind,Start=start,End=end,Notes=input.Notes};if(input.Id is not null)item.Id=input.Id;db.Appointments.Add(item);await db.SaveChangesAsync();await tx.CommitAsync();return item;
 }
 public async Task<ScheduleItem> EditBlock(string id,BlockInput input)
 {
  input=input with{Start=input.Start.ToUniversalTime(),End=input.End.ToUniversalTime()};
  var employee=await actor.Employee(input.EmployeeId,true);var item=await Accessible(id,true);
  if(item.EmployeeId!=employee||item.Kind=="Atendimento"||input.Kind!=item.Kind||input.Version is null||string.IsNullOrWhiteSpace(input.Title)||input.Title.Length>200||input.End<=input.Start||input.End-input.Start>TimeSpan.FromDays(366)||input.Notes?.Length>2000)throw new ApiError(400,"Confira o bloqueio. Profissional e tipo são preservados na edição.");
  await using var tx=await db.Database.BeginTransactionAsync();await Lock(employee);await db.Entry(item).ReloadAsync();Version(input.Version.Value,item.Version);
  if(item.Status is not ("Confirmed" or "Pending"))throw new ApiError(409,"Evento indisponível para edição.");
  if(await db.Appointments.AnyAsync(x=>x.Id!=id&&x.EmployeeId==employee&&x.Status=="Confirmed"&&x.Start<input.End&&x.End>input.Start))
   throw new ApiError(409,"Este período já está ocupado.");
  if(item.Status=="Pending")
  {
   var hours=await Hours(employee);
   if(input.Start<=clock.GetUtcNow()||!Fits(input.Start,input.End,(await Settings()).Policy(),hours.Week,hours.Days))
    throw new ApiError(409,"Escolha um horário futuro, livre e dentro da jornada.");
   item.Status="Confirmed";item.RecordedAt=clock.GetUtcNow();
  }
  item.Title=input.Title.Trim();item.Start=input.Start.ToUniversalTime();item.End=input.End.ToUniversalTime();item.Notes=input.Notes;item.Version=Guid.NewGuid();await db.SaveChangesAsync();await tx.CommitAsync();return item;
 }
}
