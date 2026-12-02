#if DEBUG
using System.Diagnostics;
using Agenda.Core;
namespace Agenda.App;
public sealed partial class DashboardPage
{
 private static IEnumerable<T> FindViews<T>(IVisualTreeElement root)where T:class
 {if(root is T value)yield return value;foreach(var child in root.GetVisualChildren())foreach(var match in FindViews<T>(child))yield return match;}
 internal void SeedCalendarMarkers()
 {
  var start=calendarMonth.AddDays(1).ToDateTime(new TimeOnly(10,0));
  birthdays=[new("birthday-qa","Cliente aniversário QA",start.Month,start.Day)];
  entries=[new(new("receipt-qa","Recebimento QA",EntryKind.Receita,DateOnly.FromDateTime(start),5000,"qa-0",true),new([],[]))];
  appointments=Enum.GetValues<EventKind>().Append(EventKind.Atendimento)
   .Select((kind,index)=>new Stored<Appointment>(new($"qa-{index}","Evento sintético",kind,start,start.AddHours(1),null,null,0),new([],[])))
   .ToArray();
 }

 internal async Task QaAgendaSummary()
 {
  var month=calendarMonth;
  var direction=month.Month==12?-1:1;
  var otherMonth=month.AddMonths(direction);
  var otherStart=otherMonth.ToDateTime(new TimeOnly(14,0));
  appointments=[..appointments,new(new("event-other-month","Evento sintético de outro mês",EventKind.Atendimento,otherStart,otherStart.AddHours(1),null,null,12000),new([],[]))];
  entries=[..entries,new(new("receipt-other-month","Recebimento sintético de outro mês",EntryKind.Receita,otherMonth,8000,"event-other-month"),new([],[]))];
  Check("mês",5,0,5000);
  await MoveMonth(direction);
  Check("mês",1,12000,8000);
  await MoveMonth(-direction);
  Check("mês",5,0,5000);
  await SelectAgendaPeriod(Period.Ano);
  Check("ano",6,12000,13000);
  await MoveYear(1);
  Check("ano",0,0,0);
  await MoveYear(-1);
  Check("ano",6,12000,13000);
  await SelectDay(month.AddDays(1),showDayGrid:true);
  Check("dia",5,0,5000);
  await SelectDay(month.AddDays(2));
  Check("dia",0,0,0);
  await SelectAgendaPeriod(Period.Mes);
  Check("mês",5,0,5000);
  await QaAppointmentCatalog();
  System.IO.File.WriteAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(),$"orbe-interaction-{Environment.ProcessId}.json"),"{\"passed\":true,\"calendarSummary\":true,\"appointmentCatalog\":true}");

  void Check(string unit,int count,long expected,long profit)
  {
   var labels=FindViews<Label>(agendaStats).Select(label=>label.Text).ToArray();
   if(!labels.Contains($"Agendamentos do {unit}")||!labels.Contains(count.ToString("D2"))||
      !labels.Contains(Finance.Currency(expected))||!labels.Contains($"Resultado do {unit}")||!labels.Contains(Finance.Currency(profit)))
    throw new Exception($"Agenda totals for the {unit} view are incorrect");
  }
 }

 private async Task QaAppointmentCatalog()
 {
  const string employeeId="calendar-service-qa";
  people=[new(employeeId,"Profissional QA",true,Guid.NewGuid())];
  repository=new(client,employeeId);
  await Navigation.PushAsync(ClientPages.List(client,employeeId),false);
  var personalClients=Navigation.NavigationStack.Last();
  await WaitFor(()=>FindViews<Label>(personalClients).Any(label=>label.Text=="Cliente sintética A"));
  if(FindViews<Button>(personalClients).Any(button=>button.Text=="Clientes da empresa"))
   throw new Exception("The personal agenda offered the company directory");
  await Navigation.PopAsync(false);
  await Navigation.PushAsync(ClientPages.Directory(client,employeeId,canManage:false),false);
  var readOnlyDirectory=Navigation.NavigationStack.Last();
  await WaitFor(()=>FindViews<Label>(readOnlyDirectory).Any(label=>label.Text=="Cliente de teste 01"));
  if(FindViews<Button>(readOnlyDirectory).Any(button=>button.Text is "Abrir ficha" or "Nova ficha"))
   throw new Exception("The employee directory offered editing controls");
#if WINDOWS
  if(Window?.Handler?.PlatformView is Microsoft.UI.Xaml.Window staffWindow&&staffWindow.Content is Microsoft.UI.Xaml.FrameworkElement staffRoot)
  {
   await WaitFor(()=>FindViews<Entry>(readOnlyDirectory).Any(entry=>entry.Width>0));
   await StartupCapture.Capture(staffRoot,System.IO.Path.Combine(System.IO.Path.GetTempPath(),$"orbe-company-read-only-{Environment.ProcessId}.png"));
  }
#endif
  await Navigation.PopAsync(false);
  await Navigation.PushAsync(ClientPages.List(client,employeeId,companyWorkspace:true,manageCompany:true),false);
  var clients=Navigation.NavigationStack.Last();
  await WaitFor(()=>FindViews<Label>(clients).Any(label=>label.Text=="Cliente sintética A"));
  var term=FindViews<Entry>(clients).Single();
  var search=FindViews<Button>(clients).Single(button=>button.Text=="Buscar");
  var newCard=FindViews<Button>(clients).Single(button=>button.Text=="Nova ficha");
  var company=FindViews<Button>(clients).Single(button=>button.Text=="Clientes da empresa");
  if(term.Parent?.Parent!=search.Parent||term.ReturnType!=ReturnType.Search||newCard.Parent!=company.Parent)
   throw new Exception("Client search or management actions are detached from their controls");
#if WINDOWS
  if(Window?.Handler?.PlatformView is Microsoft.UI.Xaml.Window clientWindow&&clientWindow.Content is Microsoft.UI.Xaml.FrameworkElement clientRoot)
  {
   await WaitFor(()=>search.Width>0&&term.Width>0);
   await StartupCapture.Capture(clientRoot,System.IO.Path.Combine(System.IO.Path.GetTempPath(),$"orbe-clients-{Environment.ProcessId}.png"));
  }
#endif
  ((IButton)company).Clicked();
  await WaitFor(()=>Navigation.NavigationStack.Last() is CloudFormPage {Title:"Clientes da empresa"});
  var directory=Navigation.NavigationStack.Last();
  bool Has(string value)=>FindViews<Label>(directory).Any(label=>label.Text==value);
  await WaitFor(()=>Has("Cliente de teste 30"));
  var directoryTerm=FindViews<Entry>(directory).Single();
  var directorySearch=FindViews<Button>(directory).Single(button=>button.Text=="Buscar");
  var directoryArchive=FindViews<Microsoft.Maui.Controls.Switch>(directory).Single();
  var createCompanyCard=FindViews<Button>(directory).Single(button=>button.Text=="Nova ficha");
  var professionalList=FindViews<Button>(directory).Single(button=>button.Text=="Clientes do profissional");
  var loadMore=FindViews<Button>(directory).Single(button=>button.Text=="Carregar mais");
  var pagination=(View)loadMore.Parent;
  if(directoryTerm.Parent?.Parent!=directorySearch.Parent||createCompanyCard.Parent!=professionalList.Parent||!Has("Final do telefone · 4801")||Has("Cliente de teste 31"))
   throw new Exception("Company directory did not show the first page under its search");
#if WINDOWS
  if(Window?.Handler?.PlatformView is Microsoft.UI.Xaml.Window directoryWindow&&directoryWindow.Content is Microsoft.UI.Xaml.FrameworkElement directoryRoot)
  {
   await WaitFor(()=>directorySearch.Width>0&&directoryTerm.Width>0);
   await StartupCapture.Capture(directoryRoot,System.IO.Path.Combine(System.IO.Path.GetTempPath(),$"orbe-company-directory-{Environment.ProcessId}.png"));
  }
#endif
  var companyCard=FindViews<Button>(directory).First(button=>button.Text=="Abrir ficha");
  await WaitFor(()=>companyCard.IsEnabled);
  ((IButton)companyCard).Clicked();
  await WaitFor(()=>Navigation.NavigationStack.Last() is CloudFormPage {Title:"Ficha da cliente"});
  var editCompanyCard=Navigation.NavigationStack.Last();
  await WaitFor(()=>FindViews<Entry>(editCompanyCard).Any(entry=>entry.Text=="Cliente de teste 01"));
  FindViews<Entry>(editCompanyCard).Single(entry=>entry.Placeholder=="Telefone").Text="4888";
  await WaitFor(()=>FindViews<Button>(editCompanyCard).Any(button=>button.Text=="Salvar ficha"&&button.IsEnabled));
  ((IButton)FindViews<Button>(editCompanyCard).Single(button=>button.Text=="Salvar ficha")).Clicked();
  await WaitFor(()=>ReferenceEquals(Navigation.NavigationStack.Last(),directory)&&Has("Final do telefone · 4888"));
  await WaitFor(()=>loadMore.IsEnabled&&pagination.IsVisible);
  ((IButton)loadMore).Clicked();
  await WaitFor(()=>Has("Cliente de teste 32")&&!pagination.IsVisible);
  await WaitFor(()=>directoryArchive.IsEnabled);
  directoryArchive.IsToggled=true;
  await WaitFor(()=>Has("Ficha arquivada de teste")&&!Has("Cliente de teste 01")&&directoryArchive.IsEnabled);
  directoryArchive.IsToggled=false;
  await WaitFor(()=>Has("Cliente de teste 01")&&!Has("Ficha arquivada de teste"));
  directoryTerm.Text="4821";
  await WaitFor(()=>directorySearch.IsEnabled);
  ((IButton)directorySearch).Clicked();
  await WaitFor(()=>Has("Cliente de teste 21")&&!Has("Cliente de teste 01"));
  directoryTerm.Text="";
  await WaitFor(()=>directorySearch.IsEnabled);
  ((IButton)directorySearch).Clicked();
  await WaitFor(()=>Has("Cliente de teste 01")&&createCompanyCard.IsEnabled);
  ((IButton)createCompanyCard).Clicked();
  await WaitFor(()=>Navigation.NavigationStack.Last() is CloudFormPage {Title:"Nova ficha"});
  var newCompanyCard=Navigation.NavigationStack.Last();
  await WaitFor(()=>FindViews<Picker>(newCompanyCard).Any());
  var agenda=FindViews<Picker>(newCompanyCard).Single();
  if(agenda.Items.Count!=2||agenda.SelectedIndex!=0)throw new Exception("Company card must offer only active agendas and default to the current one");
#if WINDOWS
  if(Window?.Handler?.PlatformView is Microsoft.UI.Xaml.Window cardWindow&&cardWindow.Content is Microsoft.UI.Xaml.FrameworkElement cardRoot)
  {
   await WaitFor(()=>agenda.Width>0);
   await StartupCapture.Capture(cardRoot,System.IO.Path.Combine(System.IO.Path.GetTempPath(),$"orbe-company-card-{Environment.ProcessId}.png"));
  }
#endif
  agenda.SelectedIndex=1;
  FindViews<Entry>(newCompanyCard).Single(entry=>entry.Placeholder=="Nome").Text="Cadastro sintético da empresa";
  await WaitFor(()=>FindViews<Button>(newCompanyCard).Any(button=>button.Text=="Salvar ficha"&&button.IsEnabled));
  ((IButton)FindViews<Button>(newCompanyCard).Single(button=>button.Text=="Salvar ficha")).Clicked();
  await WaitFor(()=>ReferenceEquals(Navigation.NavigationStack.Last(),directory)&&Has("Cadastro sintético da empresa"));
  await WaitFor(()=>professionalList.IsEnabled);
  ((IButton)professionalList).Clicked();
  await WaitFor(()=>Navigation.NavigationStack.Last() is CloudFormPage {Title:"Clientes"});
  var professionalPage=Navigation.NavigationStack.Last();
  var companyLink=FindViews<Button>(professionalPage).Single(button=>button.Text=="Clientes da empresa");
  await WaitFor(()=>companyLink.IsEnabled);
  ((IButton)companyLink).Clicked();
  await WaitFor(()=>Navigation.NavigationStack.Last() is CloudFormPage {Title:"Clientes da empresa"});
  var back=FindViews<Button>(Navigation.NavigationStack.Last()).Single(button=>button.Text=="‹ Voltar");
  await WaitFor(()=>back.IsEnabled);
  ((IButton)back).Clicked();
  await WaitFor(()=>ReferenceEquals(Navigation.NavigationStack.Last(),this));
  await client.ConfigureZone();
  repository.EmployeeId=null;
  await SwitchTab("Conta");
  var companyShortcut=FindViews<Button>(this).Single(button=>button.Text=="Clientes da empresa");
  ((IButton)companyShortcut).Clicked();
  await WaitFor(()=>Navigation.NavigationStack.Last() is CloudFormPage {Title:"Clientes da empresa"});
  var directDirectory=Navigation.NavigationStack.Last();
  var chooseProfessional=FindViews<Button>(directDirectory).Single(button=>button.Text=="Clientes do profissional");
  await WaitFor(()=>chooseProfessional.IsEnabled&&FindViews<Label>(directDirectory).Any(label=>label.Text=="Cliente de teste 01"));
  ((IButton)chooseProfessional).Clicked();
  await WaitFor(()=>Navigation.NavigationStack.Last() is CloudFormPage {Title:"Clientes do profissional"});
  var chooser=Navigation.NavigationStack.Last();
  var chooseAgenda=FindViews<Picker>(chooser).Single();
  await WaitFor(()=>chooseAgenda.Items.Count>0&&chooseAgenda.IsEnabled);
  chooseAgenda.SelectedIndex=0;
  ((IButton)FindViews<Button>(chooser).Single(button=>button.Text=="Ver fichas")).Clicked();
  await WaitFor(()=>Navigation.NavigationStack.Last() is CloudFormPage {Title:"Clientes"});
  await Navigation.PopAsync(false);
  repository.EmployeeId=employeeId;
  await SwitchTab("Agenda");
  var start=Selected.ToDateTime(new TimeOnly(10,0));
  await OpenAppointment(suggestedStart:start);
  var editor=Navigation.NavigationStack.Last();
  var open=FindViews<Button>(editor).Single(button=>button.Text=="Selecionar serviço do catálogo");
  busy=true;
  try{((IButton)open).Clicked();await WaitFor(()=>Navigation.NavigationStack.Last() is CloudFormPage {Title:"Serviço do atendimento"});}
  finally{busy=false;}
  var catalog=Navigation.NavigationStack.Last();
  await WaitFor(()=>FindViews<Button>(catalog).Any(button=>button.Text=="Selecionar"&&button.IsEnabled));
  if(FindViews<Label>(catalog).Any(label=>label.Text=="Serviço desativado"))throw new Exception("Inactive service appeared in the appointment catalog");
  ((IButton)FindViews<Button>(catalog).Single(button=>button.Text=="Selecionar")).Clicked();
  await WaitFor(()=>ReferenceEquals(Navigation.NavigationStack.Last(),editor)&&
   FindViews<Entry>(editor).Any(entry=>entry.Text=="Serviço sintético do catálogo"));
  var times=FindViews<TimePicker>(editor).ToArray();
  if(!FindViews<Entry>(editor).Any(entry=>entry.Text=="45,50")||FindViews<CheckBox>(editor).Any()||
     times[0].Time!=start.TimeOfDay||times[1].Time!=start.AddMinutes(75).TimeOfDay)
   throw new Exception("Service choice did not fill price and duration without exposing a price mode checkbox");
  var observations=FindViews<Editor>(editor).Single();
  observations.Text="Nota do atendimento";
  await PickCard(editor,"Cliente sintética A");
  if(ReadNotes(observations)!="Nota do atendimento\n\nObservação da ficha A")throw new Exception("Manual appointment notes were not filled: "+System.Text.Json.JsonSerializer.Serialize(observations.Text));
  observations.Text=ReadNotes(observations)+"\n\nComplemento A";
  await PickCard(editor,"Cliente sintética B");
  if(ReadNotes(observations)!="Nota do atendimento\n\nObservação da ficha B")throw new Exception("Notes leaked when switching the card: "+System.Text.Json.JsonSerializer.Serialize(observations.Text));
  ((IButton)FindViews<Button>(editor).Single(button=>button.Text=="Digitar dados da cliente")).Clicked();
  if(ReadNotes(observations)!="Nota do atendimento")throw new Exception("Clearing the card did not restore manual notes.");
  await PickCard(editor,"Cliente sintética A");
  if(!ReadNotes(observations).EndsWith("Complemento A"))throw new Exception("Returning to a card discarded its edited notes.");
  ((IButton)FindViews<Button>(editor).Single(button=>button.Text=="Salvar agendamento")).Clicked();
  await WaitFor(()=>ReferenceEquals(Navigation.NavigationStack.Last(),this)&&!busy);
  await OpenAppointment(suggestedStart:start.AddHours(2));
  editor=Navigation.NavigationStack.Last();
  open=FindViews<Button>(editor).Single(button=>button.Text=="Selecionar serviço do catálogo");
  ((IButton)open).Clicked();
  await WaitFor(()=>Navigation.NavigationStack.Last() is CloudFormPage {Title:"Serviço do atendimento"});
  catalog=Navigation.NavigationStack.Last();
  await WaitFor(()=>FindViews<Button>(catalog).Any(button=>button.Text=="Digitar serviço avulso"&&button.IsEnabled));
  ((IButton)FindViews<Button>(catalog).Single(button=>button.Text=="Digitar serviço avulso")).Clicked();
  await WaitFor(()=>ReferenceEquals(Navigation.NavigationStack.Last(),editor));
  FindViews<Entry>(editor).Single(entry=>entry.Placeholder=="Ex.: Atendimento individual").Text="Serviço avulso sintético";
  ((IButton)FindViews<Button>(editor).Single(button=>button.Text=="Salvar agendamento")).Clicked();
  await WaitFor(()=>ReferenceEquals(Navigation.NavigationStack.Last(),this)&&!busy);

  await OpenRecurring();
  var recurring=Navigation.NavigationStack.Last();
  FindViews<Entry>(recurring).Single(entry=>entry.Placeholder=="Nome do atendimento ou compromisso").Text="Série sintética";
  await PickCard(recurring,"Cliente sintética B");
  var recurringNotes=FindViews<Editor>(recurring).Single();
  if(ReadNotes(recurringNotes)!="Observação da ficha B")throw new Exception("Recurring appointment notes were not filled: "+System.Text.Json.JsonSerializer.Serialize(recurringNotes.Text));
  recurringNotes.Text=ReadNotes(recurringNotes)+"\n\nNota desta série";
  ((IButton)FindViews<Button>(recurring).Single(button=>button.Text=="Salvar agendamento")).Clicked();
  await WaitFor(()=>ReferenceEquals(Navigation.NavigationStack.Last(),this)&&!busy);

  async Task PickCard(Page form,string name)
  {
   var openCards=FindViews<Button>(form).Single(button=>button.Text=="Selecionar ficha da cliente");
   await WaitFor(()=>openCards.IsEnabled);
   ((IButton)openCards).Clicked();
   await WaitFor(()=>Navigation.NavigationStack.Last() is CloudFormPage {Title:"Selecionar cliente"});
   var picker=Navigation.NavigationStack.Last();
   await WaitFor(()=>FindViews<Label>(picker).Any(label=>label.Text==name));
   var card=FindViews<Border>(picker).Single(border=>border.Content is Grid row&&
    row.Children.OfType<VerticalStackLayout>().Any(stack=>stack.Children.OfType<Label>().Any(label=>label.Text==name)));
   var choose=FindViews<Button>(card).Single(button=>button.Text=="Selecionar");
   await WaitFor(()=>choose.IsEnabled);
   ((IButton)choose).Clicked();
   await WaitFor(()=>ReferenceEquals(Navigation.NavigationStack.Last(),form)&&openCards.IsEnabled);
  }

  static string ReadNotes(Editor editor)=>editor.Text?.ReplaceLineEndings("\n")??"";

  static async Task WaitFor(Func<bool> check)
  {
   for(var i=0;i<80;i++){if(check())return;await Task.Delay(50);}
   throw new Exception("Appointment catalog navigation did not finish");
  }
 }

 internal async Task QaInteractions()
 {
  var initial=calendarButtons.Values.ToArray();var nav=navigationButtons.Keys.ToArray();var month=calendarMonth;var watch=Stopwatch.StartNew();
#if WINDOWS
  var dayButton=initial.First();
  var cursorProperty=typeof(Microsoft.UI.Xaml.UIElement).GetProperty("ProtectedCursor",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!;
  var native=(Microsoft.UI.Xaml.Controls.Control)dayButton.Handler!.PlatformView!;
  var enabledCursor=cursorProperty.GetValue(native);
  if(enabledCursor is not Microsoft.UI.Input.InputSystemCursor)throw new Exception("Clickable calendar must use hand cursor");
  dayButton.IsEnabled=false;for(var attempt=0;attempt<20&&ReferenceEquals(enabledCursor,cursorProperty.GetValue(native));attempt++)await Task.Delay(50);
  if(cursorProperty.GetValue(native) is not Microsoft.UI.Input.InputSystemCursor || ReferenceEquals(enabledCursor,cursorProperty.GetValue(native)))throw new Exception("Disabled calendar must use arrow cursor");
  dayButton.IsEnabled=true;
  if(!compact&&(dayButton.WidthRequest<56||dayButton.HeightRequest<56))throw new Exception("Desktop calendar targets too small");
#endif
  await SelectDay(month.AddDays(1));var milliseconds=watch.Elapsed.TotalMilliseconds;
  var dayCell=(Grid)calendarButtons[month.AddDays(1)].Parent;
  var markers=dayCell.Children.OfType<HorizontalStackLayout>().Single();
  var colors=markers.Children.OfType<Microsoft.Maui.Controls.Shapes.Ellipse>()
   .Select(dot=>((SolidColorBrush)dot.Fill).Color).ToArray();
  if(colors.Length!=5||colors.Distinct().Count()!=5||!markers.InputTransparent)
   throw new Exception("Expected one visible marker per event type, with the day still clickable");
  if(!FindViews<Label>(agendaTimeline).Any(l=>l.Text=="Cliente aniversário QA"))throw new Exception("Birthday missing from day timeline");
  if(!FindViews<Label>(agendaTimeline).Any(l=>l.Text=="Recebimento registrado"))throw new Exception("Receipt state missing");
  if(!initial.SequenceEqual(calendarButtons.Values))throw new Exception("Calendar controls rebuilt on selection");
  if(selected!=month.AddDays(1))throw new Exception("Selected date not updated");
  await MoveMonth(1);await SelectDay(DateOnly.FromDateTime(DateTime.Today));
  if(calendarMonth.Month!=selected.Month||calendarMonth.Year!=selected.Year)throw new Exception("Today did not restore month");
  await SwitchTab("Conta");await SwitchTab("Financeiro");await SwitchTab("Agenda");
  if(!nav.SequenceEqual(navigationButtons.Keys))throw new Exception("Navigation controls rebuilt on tab change");
  var weekdayLabels=FindViews<Label>(agendaCalendar).Where(l=>new[]{"DOM","SEG","TER","QUA","QUI","SEX","SÁB"}.Contains(l.Text)).Select(l=>l.Text).ToArray();
  if(!weekdayLabels.SequenceEqual(new[]{"DOM","SEG","TER","QUA","QUI","SEX","SÁB"}))throw new Exception("Sunday-first calendar missing");
#if WINDOWS
  await SelectDay(month.AddDays(1));
  async Task Capture(string mode){
   await Task.Delay(300);
   if(Window?.Handler?.PlatformView is Microsoft.UI.Xaml.Window nativeWindow&&nativeWindow.Content is Microsoft.UI.Xaml.FrameworkElement root)
    await StartupCapture.Capture(root,System.IO.Path.Combine(System.IO.Path.GetTempPath(),$"orbe-calendar-{mode}-{Environment.ProcessId}.png"));
  }
  await Capture("month");
  await mainScroll.ScrollToAsync(agendaTimeline,ScrollToPosition.Start,false);await Capture("birthday");
  await mainScroll.ScrollToAsync(0,0,false);
#endif
  await SelectAgendaPeriod(Period.Ano);
  if(FindViews<Button>(agendaCalendar).Count(b=>System.Globalization.CultureInfo.GetCultureInfo("pt-BR").DateTimeFormat.MonthNames.Contains(b.Text,StringComparer.OrdinalIgnoreCase))!=12)
   throw new Exception("Expected 12 months in year view");
#if WINDOWS
  await Capture("year");
#endif
  await SelectDay(month.AddDays(1),showDayGrid:true);
  var daySlots=DaySlots();if(daySlots.Length!=5||daySlots.Any(s=>s.Lanes!=5)||daySlots.Select(s=>s.Lane).Distinct().Count()!=5)throw new Exception("Daily overlap columns failed");
  var begin=Selected.ToDateTime(new TimeOnly(9,0));
  appointments=[new(new("qa-day-cut","Corte feminino",EventKind.Atendimento,begin,begin.AddMinutes(90),"Cliente sintética",null,8000),new([],[])),new(new("qa-day-task","Compromisso",EventKind.Compromisso,begin.AddMinutes(90),begin.AddHours(2),null,null,0),new([],[])),new(new("qa-day-flex","Coloração",EventKind.Atendimento,begin.AddMinutes(135),begin.AddHours(4),"Cliente sintética",null,12000,true),new([],[])),new(new("qa-day-all","Evento de dia inteiro",EventKind.Outro,Selected.ToDateTime(TimeOnly.MinValue),Selected.AddDays(1).ToDateTime(TimeOnly.MinValue),null,null,0),new([],[]))];
  if(DaySlots().Length!=3||DaySlots().Any(slot=>slot.Lanes!=1)||Math.Abs(DaySlots()[0].End-DaySlots()[0].Start-90)>0.01)throw new Exception("Duration and all-day layout failed");
  dayScrollDate=null;UpdateAgendaDay();RefreshAgendaCalendar();
  await mainScroll.ScrollToAsync(agendaCalendar,ScrollToPosition.Start,false);
  if(FindViews<Label>(agendaCalendar).Count(l=>l.Text is {} label&&label.Length==5&&label.EndsWith(":00"))!=24)throw new Exception("Daily hours missing");
#if WINDOWS
  await Capture("day");
#endif
  var nextDay=Selected.AddDays(1);await SelectDay(nextDay);
  if(selected!=nextDay||calendarButtons.Count!=0)throw new Exception("Day view navigation failed");
#if WINDOWS
  await Capture("day-empty");
#endif
  var scopeId="quick-professional-qa";people=[new(scopeId,"Profissional QA",true,Guid.NewGuid())];repository=new(client,scopeId);
  var requested=Selected.ToDateTime(new TimeOnly(14,30));await QuickAppointment(requested);await Task.Delay(250);
  var editor=Navigation.NavigationStack.Last();
  var dateFields=FindViews<DatePicker>(editor).ToArray();var timeFields=FindViews<TimePicker>(editor).ToArray();
  if(editor is not EditorPage||dateFields.Length!=2||timeFields.Length!=2||dateFields[0].Date?.Date!=requested.Date||timeFields[0].Time!=requested.TimeOfDay||timeFields[1].Time!=requested.AddHours(1).TimeOfDay)throw new Exception("Quick scheduling must prefill selected date/time");
#if WINDOWS
  await Capture("quick");
#endif
  await Navigation.PopAsync(false);
  System.IO.File.WriteAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(),$"orbe-interaction-{Environment.ProcessId}.json"),System.Text.Json.JsonSerializer.Serialize(new{passed=true,selectionWorkMs=milliseconds,calendarControlsReused=42,navigationControlsReused=nav.Length}));
 }
}
#endif
