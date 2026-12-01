using Agenda.Core;
using static Agenda.App.OrbeUi;

namespace Agenda.App;

public sealed partial class DashboardPage
{
    private sealed record AppointmentService(string Id,string Name,int DurationMinutes,long PriceCents,bool Enabled);

    private sealed class AppointmentNotesDraft(Editor editor)
    {
        private readonly Dictionary<string,string?> draftsByCard=new();
        private string? cardId;
        private string? manualDraft;

        internal void Select(ClientCardDetails? card)
        {
            if(card?.Id==cardId)return;
            if(cardId is null)manualDraft=editor.Text;
            else draftsByCard[cardId]=editor.Text;

            cardId=card?.Id;
            if(cardId is null||card is null)
                editor.Text=manualDraft;
            else if(draftsByCard.TryGetValue(cardId,out var draft))
                editor.Text=draft;
            else
                editor.Text=string.Join("\n\n",new[]{manualDraft,card.Observations}.Where(value=>!string.IsNullOrWhiteSpace(value)));
        }

        internal string? TextToSave()
        {
            if(editor.Text?.Length>2000)
                throw new ArgumentException("As observações do agendamento podem ter até 2.000 caracteres. Encurte o texto antes de salvar.");
            return editor.Text;
        }
    }

    private Page AppointmentCatalog(string employeeId,Func<AppointmentService?,Task> select)
    {
        var page=new CloudFormPage(client,"Serviço do atendimento");
        async Task Choose(AppointmentService? service)
        {
            await page.Navigation.PopAsync(false);
            await select(service);
        }
        page.SetActions("Digitar serviço avulso",()=>Choose(null));
        page.Load=async()=>{
            var services=await client.Get<AppointmentService[]>("team/services?employeeId="+Uri.EscapeDataString(employeeId));
            page.Fields.Children.Clear();
            foreach(var service in services.Where(item=>item.Enabled))
            {
                page.Fields.Add(Card(Stack(8,Text(service.Name,17,Ink,true),
                    Text(ServiceDuration.Format(service.DurationMinutes)+" · "+Finance.Currency(service.PriceCents),13,Muted),
                    Button("Selecionar",()=>page.Run(()=>Choose(service)),primary:true)),16));
            }
            if(page.Fields.Children.Count==0)page.Fields.Add(Text("Nenhum serviço ativo neste catálogo.",14,Muted));
        };
        return page;
    }

    private Task OpenAppointment(Stored<Appointment>? original=null,CloudAgendaRepository? reviewRepository=null,DateTime? suggestedStart=null,CloudAgendaRepository? bookingRepository=null)
    {
        var destination=reviewRepository??bookingRepository??repository;
        if(destination?.EmployeeId is not {} employeeId)return NeedConnection();
        if(original is null&&people.Any(x=>x.Id==employeeId&&!x.Enabled))return DisplayAlertAsync("Profissional inativo","Você pode consultar e ajustar o histórico. Reative o profissional antes de criar novos atendimentos.","Entendi");
        var a=original?.Value;var eventId=a?.Id??Guid.NewGuid().ToString("N");
        var title=Input("Ex.: Atendimento individual",a?.Title);var person=Input("Nome da pessoa ou cliente",a?.Client);
        var phone=Input("Telefone da cliente",a?.ManualClientPhone);phone.Keyboard=Keyboard.Telephone;phone.MaxLength=40;
        var phoneField=Field("Telefone · opcional",phone,"Fica salvo neste agendamento.");
        var notes=new Editor{Text=a?.Notes,Placeholder="Algum detalhe importante para este compromisso?",AutoSize=EditorAutoSizeOption.TextChanges,MinimumHeightRequest=90,TextColor=Ink,PlaceholderColor=Dim,FontSize=14};
        var notesDraft=new AppointmentNotesDraft(notes);
        var priceFrom=a?.PriceFrom??true;
        var kind=new Picker{Title="Escolha o tipo",ItemsSource=Enum.GetNames<EventKind>(),SelectedIndex=(int)(a?.Kind??EventKind.Atendimento)};
        kind.IsEnabled=original is null;
        var initial=a?.Start??suggestedStart??Selected.ToDateTime(new(9,0));
        var from=new DatePicker{Date=initial,Format="dd/MM/yyyy"};
        var fromTime=new TimePicker{Time=initial.TimeOfDay,Format="HH:mm"};
        var until=new DatePicker{Date=a?.End??initial.AddHours(1),Format="dd/MM/yyyy"};
        var untilTime=new TimePicker{Time=(a?.End??initial.AddHours(1)).TimeOfDay,Format="HH:mm"};
        var amount=Input("0,00",((a?.ExpectedCents??0)/100m).ToString("F2",Finance.Brazilian));amount.Keyboard=Keyboard.Numeric;
        var hasLinkedClient=original is {Snapshot.Valores.Length:>2}&&
            (original.Snapshot.Valores[1].ValueKind==System.Text.Json.JsonValueKind.String||
             original.Snapshot.Valores[2].ValueKind==System.Text.Json.JsonValueKind.String);
        if(original is {Snapshot.Valores.Length:>1}&&original.Snapshot.Valores[1].ValueKind==System.Text.Json.JsonValueKind.String)person.IsReadOnly=true;
        void UpdateKind(){var service=kind.SelectedIndex==(int)EventKind.Atendimento;amount.IsEnabled=service;person.IsEnabled=service;}
        ClientCardDetails? selectedCard=null;
        AppointmentService? selectedService=null;
        string? manualName=person.Text;
        var fixedStart=original is not null||suggestedStart is not null;
        var customEnd=false;
        var updatingPeriod=false;
        var selectedInfo=Text("",13,Muted);
        var clientSelection=Stack(8,selectedInfo);
        var suggestionInfo=Text("",13,Muted);
        var useManualClient=Button("Digitar dados da cliente",()=>{
            selectedCard=null;person.Text=manualName;person.IsReadOnly=false;selectedInfo.Text="";
            notesDraft.Select(null);
            clientSelection.IsVisible=false;phoneField.IsVisible=true;
            return Task.CompletedTask;
        },quiet:true);
        clientSelection.Add(useManualClient);
        var selectCard=Button("Selecionar ficha da cliente",async()=>await Navigation.PushAsync(
            ClientPages.List(client,destination.EmployeeId,card=>{
                if(selectedCard is null)manualName=person.Text;
                selectedCard=card;person.Text=card.Name;person.IsReadOnly=true;
                selectedInfo.Text=card.Phone??"";
                selectedInfo.IsVisible=!string.IsNullOrWhiteSpace(card.Phone);
                notesDraft.Select(card);
                clientSelection.IsVisible=true;phoneField.IsVisible=false;
            }),false),quiet:true);
        async Task ApplyService(AppointmentService? service,EditorPage editor)
        {
            selectedService=service;
            suggestionInfo.Text="";
            if(service is null)return;
            title.Text=service.Name;amount.Text=(service.PriceCents/100m).ToString("F2",Finance.Brazilian);
            customEnd=false;
            SetServiceEnd();
            if(fixedStart)return;
            var day=DateOnly.FromDateTime(from.Date??initial);
            (DateTime Start,DateTime End)? slot;
            try{slot=await destination.SuggestAppointment(day,service.DurationMinutes);}
            catch(CloudException)
            {
                if(CanApplySuggestion())suggestionInfo.Text="Você pode preencher o horário manualmente.";
                return;
            }
            if(!CanApplySuggestion())return;
            if(slot is not {} proposed){suggestionInfo.Text="Sem horário sugerido. Preencha o período do atendimento.";return;}
            updatingPeriod=true;
            from.Date=proposed.Start.Date;fromTime.Time=proposed.Start.TimeOfDay;
            until.Date=proposed.End.Date;untilTime.Time=proposed.End.TimeOfDay;
            updatingPeriod=false;
            suggestionInfo.Text="Horário sugerido pela agenda. Você pode editar.";

            bool CanApplySuggestion()=>selectedService==service&&!fixedStart&&!customEnd&&
                kind.SelectedIndex==(int)EventKind.Atendimento&&DateOnly.FromDateTime(from.Date??initial)==day&&
                ReferenceEquals(editor.Navigation.NavigationStack.LastOrDefault(),editor);
        }
        var selectService=Button("Selecionar serviço do catálogo",()=>{
            if(Navigation.NavigationStack.LastOrDefault() is not EditorPage editor)return Task.CompletedTask;
            return editor.Navigation.PushAsync(AppointmentCatalog(employeeId,service=>ApplyService(service,editor)),false);
        },quiet:true);
        void SetServiceEnd()
        {
            if(selectedService is null||customEnd||updatingPeriod||kind.SelectedIndex!=(int)EventKind.Atendimento)return;
            var finish=(from.Date??initial).Date+(fromTime.Time??TimeSpan.Zero)+TimeSpan.FromMinutes(selectedService.DurationMinutes);
            updatingPeriod=true;
            until.Date=finish.Date;untilTime.Time=finish.TimeOfDay;
            updatingPeriod=false;
        }
        void StartChanged()
        {
            if(updatingPeriod)return;
            fixedStart=true;suggestionInfo.Text="";
            SetServiceEnd();
        }
        void SetAppointmentControls()
        {
            UpdateKind();
            var isAppointment=kind.SelectedIndex==(int)EventKind.Atendimento;
            notesDraft.Select(isAppointment?selectedCard:null);
            selectCard.IsVisible=selectService.IsVisible=original is null&&isAppointment;
            clientSelection.IsVisible=selectCard.IsVisible&&selectedCard is not null;
            suggestionInfo.IsVisible=selectService.IsVisible;
            phoneField.IsVisible=isAppointment&&!hasLinkedClient&&selectedCard is null;
        }
        from.DateSelected+=(_,_)=>StartChanged();
        fromTime.PropertyChanged+=(_,eventArgs)=>{if(eventArgs.PropertyName==nameof(TimePicker.Time))StartChanged();};
        until.DateSelected+=(_,_)=>{if(!updatingPeriod)customEnd=true;};
        untilTime.PropertyChanged+=(_,eventArgs)=>{if(!updatingPeriod&&eventArgs.PropertyName==nameof(TimePicker.Time))customEnd=true;};
        kind.SelectedIndexChanged+=(_,_)=>SetAppointmentControls();
        SetAppointmentControls();
        var transfer=Button("Transferir para outro profissional",async()=>{
            if(original is null)return;
            var available=people.Where(x=>x.Enabled&&x.Id!=destination.EmployeeId).ToArray();
            if(available.Length==0){await DisplayAlertAsync("Transferir atendimento","Nenhum outro profissional ativo nesta empresa.","OK");return;}
            var labels=available.Select((x,index)=>$"{index+1}. {x.DisplayName}").ToArray();
            var chosen=await DisplayActionSheetAsync("Transferir no mesmo horário","Voltar",null,labels);
            var index=Array.IndexOf(labels,chosen);
            if(index<0||!await DisplayAlertAsync("Transferir atendimento?",available[index].DisplayName,"Transferir","Voltar"))return;
            try
            {
                await client.Post<System.Text.Json.JsonElement>("team/appointments/"+Uri.EscapeDataString(eventId)+"/transfer",
                    new{version=original.Snapshot.Valores[0].GetGuid(),employeeId=available[index].Id});
                await DisplayAlertAsync("Atendimento transferido","Confira o profissional de destino na agenda.","OK");
                skipNextAppearance=true;
                await Navigation.PopAsync(false);
                await Refresh();
            }
            catch(Exception error){await DisplayAlertAsync("Transferir atendimento",error.Message,"OK");}
        },quiet:true);
        transfer.IsVisible=profile.Owner&&a is {Kind:EventKind.Atendimento}&&a.Start>client.Local(DateTimeOffset.UtcNow);
        var reschedule=Button("Remarcar para o início preenchido",async()=>{
            if(original is null||!await DisplayAlertAsync("Remarcar atendimento?","A duração será preservada e a cliente receberá um aviso.","Remarcar","Voltar"))return;
            try
            {
                var start=client.Instant((from.Date??initial).Date+(fromTime.Time??TimeSpan.Zero));
                await client.Post<System.Text.Json.JsonElement>("team/appointments/"+Uri.EscapeDataString(eventId)+"/reschedule",
                    new{version=original.Snapshot.Valores[0].GetGuid(),start});
                skipNextAppearance=true;
                await Navigation.PopAsync(false);
                await Refresh();
            }
            catch(Exception error){await DisplayAlertAsync("Remarcar atendimento",error.Message,"OK");}
        },quiet:true);
        reschedule.IsVisible=transfer.IsVisible;
        var fields=new View[]{Field("Título do agendamento",title),selectService,Columns(!compact,Field("Tipo de evento",kind),Field("Pessoa ou cliente · opcional",person)),selectCard,clientSelection,phoneField,transfer,Rule(),
            Text("Quando acontece?",18,Ink,true),Columns(!compact,Field("Data de início",from),Field("Horário de início",fromTime)),
            Columns(!compact,Field("Data de término",until),Field("Horário de término",untilTime)),suggestionInfo,reschedule,Rule(),
            Field("Valor previsto · R$",amount,priceFrom?"Informe o valor recebido após o atendimento.":"O valor fixo será lançado automaticamente após o término."),Field("Observações · opcional",notes)};
        return OpenForm(reviewRepository is not null?"Remarcar ocorrência":a is null?"Novo agendamento":"Editar agendamento","Reserve um momento na sua rotina.","calendar",fields,async()=>
        {
            var eventKind=(EventKind)kind.SelectedIndex;
            var value=new Appointment(eventId,title.Text??"",eventKind,(from.Date??DateTime.Today).Date+(fromTime.Time??TimeSpan.Zero),
                (until.Date??DateTime.Today).Date+(untilTime.Time??TimeSpan.Zero),person.Text,notesDraft.TextToSave(),Finance.ParseCents(amount.Text??"0"),eventKind==EventKind.Atendimento&&priceFrom)
                {ManualClientPhone=phoneField.IsVisible?phone.Text:null};value.Validate();
            if(ReferenceEquals(destination,repository)&&reviewRepository is null&&appointments.Any(x=>x.Value.Id!=value.Id&&x.Value.Start<value.End&&x.Value.End>value.Start)){
                await DisplayAlertAsync("Já existe um evento neste horário","Escolha outro período ou ajuste o evento existente antes de salvar.","Entendi");return false;
            }
            await destination.Save(value,original?.Snapshot,selectedCard?.Id,selectedService?.Id);return true;
        });
    }
    private Task OpenEntry(Appointment? appointment=null)
    {
        if(repository is null)return NeedConnection();
        if(appointment is not null&&entries.FirstOrDefault(e=>e.Value.AppointmentId==appointment.Id&&e.Value.Kind==EntryKind.Receita) is {} receipt)return EditReceipt(receipt);
        var description=Input("Ex.: Recebimento de atendimento",appointment?.Title);
        var kind=new Picker{Title="Tipo",ItemsSource=new[]{"Recebimento","Despesa"},SelectedIndex=0};
        var when=new DatePicker{Date=Selected.ToDateTime(TimeOnly.MinValue),Format="dd/MM/yyyy"};
        var amount=Input("0,00",appointment is null||appointment.PriceFrom?"":(appointment.ExpectedCents/100m).ToString("F2",Finance.Brazilian));amount.Keyboard=Keyboard.Numeric;
        var id=Guid.NewGuid().ToString("N");
        var choices=appointments.Select(x=>x.Value).OrderBy(x=>x.Start).ToArray();
        var linked=new Picker{Title="Agendamento vinculado",ItemsSource=new[]{"Sem vínculo"}.Concat(choices.Select(x=>$"{x.Start:dd/MM/yyyy HH:mm} · {x.Title}")).ToArray(),SelectedIndex=appointment is null?0:Array.FindIndex(choices,x=>x.Id==appointment.Id)+1};
        return OpenForm("Novo lançamento","Cada movimento deixa suas finanças mais claras.","wallet",[
            Field("Descrição",description),Columns(!compact,Field("Tipo de movimentação",kind),Field("Data efetiva",when)),
            Field("Valor · R$",amount,"Informe o valor efetivamente recebido ou gasto."),
            Field("Agendamento vinculado · opcional",linked,"Excluir o agendamento também excluirá os lançamentos vinculados a ele. Sem vínculo, o lançamento será mantido."),
            Card(Text("Este lançamento será incluído no resultado do dia, mês e ano da data escolhida.",12,Muted),16,CanvasColor)],async()=>
        {
            if(repository is null){await NeedConnection();return false;}
            await repository.Save(new MoneyEntry(id,description.Text??"",(EntryKind)kind.SelectedIndex,DateOnly.FromDateTime(when.Date??DateTime.Today),Finance.ParseCents(amount.Text??""),linked.SelectedIndex>0?choices[linked.SelectedIndex-1].Id:null));return true;
        });
    }
    private Task EditReceipt(Stored<MoneyEntry> stored)
    {
        var e=stored.Value;var description=Input("Descrição",e.Description);var amount=Input("0,00",(e.Cents/100m).ToString("F2",Finance.Brazilian));amount.Keyboard=Keyboard.Numeric;
        var day=new DatePicker{Date=e.Date.ToDateTime(TimeOnly.MinValue),Format="dd/MM/yyyy"};
        return OpenForm("Editar recebimento","Atualize o lançamento existente sem duplicar valores.","wallet",[
            Text(e.Automatic?"Registrado automaticamente após o atendimento":"Recebimento registrado",14,Mint,true),Field("Descrição",description),Field("Valor recebido · R$",amount),Field("Data efetiva",day)],async()=>{
            await client.Put<System.Text.Json.JsonElement>("team/entries/"+Uri.EscapeDataString(e.Id),new{version=stored.Snapshot.Valores[0].GetGuid(),description=description.Text,date=DateOnly.FromDateTime(day.Date??DateTime.Today),cents=Finance.ParseCents(amount.Text??"")});return true;
        });
    }
    private async Task OpenForm(string title,string subtitle,string glyph,View[] fields,Func<Task<bool>> save)
    {
        var page=new EditorPage{Title=title,BackgroundColor=CanvasColor,SafeAreaEdges=SafeAreaEdges.All};NavigationPage.SetHasNavigationBar(page,false);
        var root=new Grid{RowDefinitions=new(){new(GridLength.Auto),new(GridLength.Star),new(GridLength.Auto)},Padding=new Thickness(compact?18:32,18),RowSpacing=20,MaximumWidthRequest=780,HorizontalOptions=LayoutOptions.Fill};
        var back=Button("‹  Voltar",async()=>{await Navigation.PopAsync(false);},quiet:true);
        var cancel=Button("Cancelar",async()=>{await Navigation.PopAsync(false);});
        var titleRow=new Grid{ColumnDefinitions=new(){new(GridLength.Auto),new(GridLength.Star)},ColumnSpacing=12};
        titleRow.Add(Card(Icon(glyph,Violet,24),12,Color.FromArgb("#28213F"),Colors.Transparent,12));titleRow.Add(Stack(4,Text(title,compact?24:28,Ink,true),Text(subtitle,12,Muted)),1);
        var heading=Stack(8,back,titleRow);
        root.Add(heading);
        var fieldStack=Stack(20,fields);

        var form=Card(fieldStack,compact?18:26);root.Add(new ScrollView{Content=form,VerticalScrollBarVisibility=ScrollBarVisibility.Never},0,1);
        var info=Text("",12,Coral);info.IsVisible=false;
        var feedback=Stack(12,info);bool saving=false;
        var saveButton=Button("Salvar "+(glyph=="calendar"?"agendamento":"lançamento"),async()=>
        {
            if(saving)return;saving=true;page.Saving=true;back.IsEnabled=cancel.IsEnabled=false;
            try{if(!await save())return;skipNextAppearance=true;await Navigation.PopAsync(false);await Refresh();}
            catch(Exception e){info.IsVisible=true;info.Text=FriendlyError(e)+(e is CloudException?" Atualize a tela principal antes de repetir, pois a gravação pode ter sido concluída.":"");}
            finally{saving=false;page.Saving=false;back.IsEnabled=cancel.IsEnabled=true;}
        },primary:true);

        feedback.Add(Between(cancel,saveButton));root.Add(feedback,0,2);page.Content=root;
        await Navigation.PushAsync(page,false);
    }
}

internal sealed class EditorPage:ContentPage
{
    public bool Saving{get;set;}
    protected override bool OnBackButtonPressed()=>Saving||base.OnBackButtonPressed();
}
