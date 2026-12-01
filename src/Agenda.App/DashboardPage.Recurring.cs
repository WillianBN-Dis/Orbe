using Agenda.Core;
using static Agenda.App.OrbeUi;

namespace Agenda.App;

public sealed partial class DashboardPage
{
 private sealed record RecurringClient(string FullName);
 private sealed record RecurringResult(int Count,int Pending);

 private Task OpenRecurring()
 {
  if(repository?.EmployeeId is not {} employee)return NeedConnection();
  var seriesId=Guid.NewGuid();
  var title=Input("Nome do atendimento ou compromisso");
  var notes=new Editor{Placeholder="Observações do agendamento",AutoSize=EditorAutoSizeOption.TextChanges,MinimumHeightRequest=80,TextColor=Ink,PlaceholderColor=Dim,FontSize=14};
  var notesDraft=new AppointmentNotesDraft(notes);
  var kinds=Enum.GetNames<EventKind>();
  var kind=new Picker{ItemsSource=kinds,SelectedIndex=0};
  var date=new DatePicker{Date=Selected.ToDateTime(TimeOnly.MinValue),Format="dd/MM/yyyy"};
  var start=new TimePicker{Time=TimeSpan.FromHours(9),Format="HH:mm"};
  var end=new TimePicker{Time=TimeSpan.FromHours(10),Format="HH:mm"};
  var frequency=Input("Ex.: 15","7");
  frequency.Keyboard=Keyboard.Numeric;
  var notifyUnavailable=new CheckBox{IsChecked=true};
  var counts=Enumerable.Range(2,51).ToArray();
  var count=new Picker{ItemsSource=counts,SelectedIndex=2};
  var amount=Input("0,00","0,00");
  amount.Keyboard=Keyboard.Numeric;
  AppointmentService? catalogService=null;
  var periodHint=Text("",12,Coral);periodHint.IsVisible=false;
  var selectService=Button("Selecionar serviço do catálogo",()=>{
   if(Navigation.NavigationStack.LastOrDefault() is not EditorPage editor)return Task.CompletedTask;
   return editor.Navigation.PushAsync(AppointmentCatalog(employee,service=>{
    catalogService=service;periodHint.IsVisible=false;
    if(service is not null)
    {
     title.Text=service.Name;amount.Text=(service.PriceCents/100m).ToString("F2",Finance.Brazilian);
     UpdateEnd();
    }
    return Task.CompletedTask;
   }),false);
  },quiet:true);
  void UpdateEnd()
  {
   if(kind.SelectedIndex!=0||catalogService is null||start.Time is not {} begin)return;
   var finish=begin+TimeSpan.FromMinutes(catalogService.DurationMinutes);
   end.Time=finish<TimeSpan.FromDays(1)?finish:null;
   periodHint.Text="A série termina no mesmo dia. Antecipe o início ou ajuste o horário de término.";
   periodHint.IsVisible=end.Time is null;
  }
  start.PropertyChanged+=(_,args)=>{if(args.PropertyName==nameof(TimePicker.Time))UpdateEnd();};
  end.PropertyChanged+=(_,args)=>{if(args.PropertyName==nameof(TimePicker.Time)&&end.Time is not null)periodHint.IsVisible=false;};

  var person=Input("Nome da cliente");
  var phone=Input("Telefone da cliente");phone.Keyboard=Keyboard.Telephone;phone.MaxLength=40;
  var manualContact=Stack(10,Field("Nome da cliente · opcional",person),Field("Telefone · opcional",phone,"Fica salvo apenas nos agendamentos desta série."));
  ClientCardDetails? selectedCard=null;
  var username=Input("Ex.: maria.silva");
  var result=Text("",14,Muted);
  string? confirmedUsername=null;
  username.TextChanged+=(_,_)=>{confirmedUsername=null;result.Text="";};
  var usernameLookup=Stack(10,Field("Usuário da cliente",username),
   Button("Localizar cliente",async()=>{
    var candidate=username.Text?.Trim();
    if(string.IsNullOrWhiteSpace(candidate)){result.Text="Informe o nome de usuário da cliente.";return;}
    try{
     var found=await client.Get<RecurringClient>($"team/recurring/client?employeeId={Uri.EscapeDataString(employee)}&username={Uri.EscapeDataString(candidate!)}");
     if(username.Text?.Trim()!=candidate)return;
     confirmedUsername=candidate;result.Text="Cliente selecionada: "+found.FullName;
    }catch(Exception e){result.Text=FriendlyError(e);}
   }),result);
  usernameLookup.IsVisible=false;
  var cardLabel=Text("",14,Muted);
  var cardDetails=Stack(8,cardLabel);
  cardDetails.IsVisible=false;
  Task UseManualContact()
  {
   selectedCard=null;username.Text="";confirmedUsername=null;result.Text="";
   notesDraft.Select(null);
   cardDetails.IsVisible=usernameLookup.IsVisible=false;
   manualContact.IsVisible=true;
   return Task.CompletedTask;
  }
  cardDetails.Add(Button("Digitar dados da cliente",UseManualContact,quiet:true));
  var selectCard=Button("Selecionar ficha da cliente",()=>Navigation.PushAsync(ClientPages.List(client,employee,card=>{
   selectedCard=card;username.Text="";confirmedUsername=null;result.Text="";
   cardLabel.Text=string.Join("\n",new[]{card.Name,card.Phone}.Where(value=>!string.IsNullOrWhiteSpace(value)));
   notesDraft.Select(card);
   usernameLookup.IsVisible=manualContact.IsVisible=false;cardDetails.IsVisible=true;
  }),false),quiet:true);
  var lookupByUsername=Button("Vincular pelo nome de usuário",()=>{
   selectedCard=null;notesDraft.Select(null);cardDetails.IsVisible=manualContact.IsVisible=false;usernameLookup.IsVisible=true;
   return Task.CompletedTask;
  },quiet:true);
  usernameLookup.Add(Button("Digitar dados da cliente",UseManualContact,quiet:true));
  var clientFields=Stack(12,selectService,selectCard,cardDetails,manualContact,lookupByUsername,usernameLookup,Field("Valor previsto · R$",amount));
  kind.SelectedIndexChanged+=(_,_)=>{
   clientFields.IsVisible=kind.SelectedIndex==0;
   notesDraft.Select(clientFields.IsVisible?selectedCard:null);
   periodHint.IsVisible=clientFields.IsVisible&&catalogService is not null&&end.Time is null;
  };
  return OpenForm("Agendamento fixo","Repita no mesmo horário, a cada intervalo de dias.","calendar",
   [Field("Nome",title),Field("Tipo",kind),clientFields,Rule(),Field("Primeira data",date),
    Columns(!compact,Field("Horário de início",start),Field("Horário de término",end)),periodHint,
    Columns(!compact,Field("Repetir a cada quantos dias?",frequency),Field("Número de ocorrências",count)),
    Stack(4,Row(8,notifyUnavailable,Text("Avisar se precisar remarcar",14,Ink)),Text("Ocorrências fora da jornada ou ocupadas ficam pendentes para revisão.",12,Muted)),Field("Observações · opcional",notes)],async()=>{
    var service=kind.SelectedIndex==0;
    if(service&&usernameLookup.IsVisible&&confirmedUsername is null)
     throw new ArgumentException("Localize e confirme a cliente antes de salvar.");
    if(!int.TryParse(frequency.Text,out var days)||days is <1 or >365)
     throw new ArgumentException("Informe um intervalo de 1 a 365 dias.");
    if(start.Time is not {} begin||end.Time is not {} finish||finish<=begin)
     throw new ArgumentException("Informe horários de início e término no mesmo dia.");
    var saved=await client.Post<RecurringResult>("team/recurring",new{
     seriesId,employeeId=employee,title=title.Text??"",kind=kinds[kind.SelectedIndex],
     clientUsername=service&&usernameLookup.IsVisible?confirmedUsername:null,clientCardId=service?selectedCard?.Id:null,
     serviceId=service?catalogService?.Id:null,legacyClient=service&&manualContact.IsVisible?person.Text:null,
     manualClientPhone=service&&manualContact.IsVisible?phone.Text:null,
     notes=notesDraft.TextToSave(),firstDate=DateOnly.FromDateTime(date.Date??DateTime.Today),
     startTime=TimeOnly.FromTimeSpan(begin),endTime=TimeOnly.FromTimeSpan(finish),
     everyDays=days,count=counts[count.SelectedIndex],notifyUnavailable=notifyUnavailable.IsChecked,
     expectedCents=service?Finance.ParseCents(amount.Text??"0"):0L
    });
    if(saved.Pending>0&&Navigation.NavigationStack.LastOrDefault() is EditorPage editor)
     await editor.DisplayAlertAsync("Série criada",$"{saved.Pending} ocorrência(s) aguardam remarcação na aba Notificações.","Entendi");
    return true;
   });

 }
}
