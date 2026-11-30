using Agenda.Core;
using static Agenda.App.OrbeUi;

namespace Agenda.App;

public sealed partial class DashboardPage
{
    private View Stat(string label, string value, string caption, string glyph, Color tint, bool featured=false)
    {
        var top=Between(Text(label,12,featured?Color.FromArgb("#CEC5EF"):Muted,true),Card(Icon(glyph,tint,18),8,featured?Color.FromArgb("#3B315A"):tint.WithAlpha(.10f),Colors.Transparent,10));
        return Card(Stack(14,top,Text(value,compact?25:28,featured?(tint==Coral?Coral:Ink):tint,true),Text(caption,11,featured?Color.FromArgb("#B7AFCF"):Dim)),20,
            featured?Color.FromArgb("#2C2345"):Surface,featured?Color.FromArgb("#4E3F70"):Line);
    }
    private Grid StatRow(params View[] views)
    {
        var g=new Grid { ColumnSpacing=14,RowSpacing=14 };
        if(compact) { var cards=new HorizontalStackLayout { Spacing=12 }; foreach(var v in views){v.WidthRequest=240;cards.Add(v);} g.Add(new ScrollView { Orientation=ScrollOrientation.Horizontal, HorizontalScrollBarVisibility=ScrollBarVisibility.Never,Content=cards }); }
        else { for(int i=0;i<views.Length;i++){g.ColumnDefinitions.Add(new(GridLength.Star));g.Add(views[i],i);} }
        return g;
    }
    private ContentView agendaStats=new(),agendaCalendar=new(),agendaTimeline=new();
    private Period agendaPeriod=Period.Mes;
    private readonly Dictionary<DateOnly,Button> calendarButtons=new();
    private Task SelectDay(DateOnly day,bool showDayGrid=false)
    {
        var monthChanged=day.Month!=calendarMonth.Month||day.Year!=calendarMonth.Year;
        var periodChanged=showDayGrid&&agendaPeriod!=Period.Dia;
        if(selected==day&&!monthChanged&&!periodChanged)return Task.CompletedTask;
        var previous=selected;
        selected=day;
        if(showDayGrid)agendaPeriod=Period.Dia;
        if(monthChanged)calendarMonth=new(day.Year,day.Month,1);
        if(monthChanged||agendaPeriod==Period.Dia)RefreshAgendaCalendar();
        else
        {
            if(calendarButtons.TryGetValue(previous,out var old))StyleDay(old,previous);
            if(calendarButtons.TryGetValue(day,out var current))StyleDay(current,day);
        }
        UpdateAgendaDay();
        return Task.CompletedTask;
    }
    private void StyleDay(Button button,DateOnly day)
    {
        var active=day==Selected;var today=day==DateOnly.FromDateTime(DateTime.Today);
        button.FontFamily=active?"OpenSansSemibold":"OpenSansRegular";button.BackgroundColor=active?Violet:today?Raised:Colors.Transparent;
        button.TextColor=active?CanvasColor:day.Month==calendarMonth.Month?Ink:Dim;button.BorderWidth=today&&!active?1:0;button.BorderColor=Violet.WithAlpha(.5f);
    }
    private void RenderAgenda()
    {
        agendaStats=new ContentView();
        agendaCalendar=new ContentView();
        agendaTimeline=new ContentView();
        UpdateAgendaDay();RefreshAgendaCalendar();
        body.Add(agendaStats);body.Add(Columns(Wide,agendaCalendar,agendaTimeline,1.3,1));
    }
    private void UpdateAgendaDay()
    {
        var today=appointments.Where(a=>a.Value.Intersects(Selected)).OrderBy(a=>a.Value.Start).ToArray();
        agendaTimeline.Content=BuildTimeline(today);
    }
    private void RefreshAgendaCalendar()
    {
        var date=agendaPeriod==Period.Dia?Selected:calendarMonth;
        var unit=agendaPeriod switch{Period.Dia=>"dia",Period.Mes=>"mês",_=>"ano"};
        var period=PeriodLabel(date,agendaPeriod);
        var summary=AgendaSummary.Calculate(appointments.Select(a=>a.Value),entries.Select(e=>e.Value),date,agendaPeriod);
        agendaStats.Content=StatRow(Stat($"Agendamentos do {unit}",HasData?summary.Count.ToString("D2"):"—","Atendimentos, compromissos e pausas","calendar",Violet),
            Stat("Valor previsto",HasData?Finance.Currency(summary.ExpectedCents):"—",period,"wallet",Blue),
            Stat($"Resultado do {unit}",HasData?Finance.Currency(summary.Profit):"—","Recebimentos menos despesas",summary.Profit<0?"down":"arrow",summary.Profit<0?Coral:Mint,true));
        agendaCalendar.Content=BuildCalendar();
    }
    private Task SelectAgendaPeriod(Period period)
    {
        if(agendaPeriod==period)return Task.CompletedTask;
        if(period==Period.Dia)
        {
            var day=Selected.Year==calendarMonth.Year&&Selected.Month==calendarMonth.Month?Selected:calendarMonth;
            return SelectDay(day,showDayGrid:true);
        }
        agendaPeriod=period;
        RefreshAgendaCalendar();
        return Task.CompletedTask;
    }
    private View BuildCalendar()
    {
        calendarButtons.Clear();
        var modes=Row(4);
        foreach(var (label,period) in new[]{("Dia",Period.Dia),("Mês",Period.Mes),("Ano",Period.Ano)}){
         var option=Button(label,()=>SelectAgendaPeriod(period),quiet:true);
         option.BackgroundColor=period==agendaPeriod?Raised:Colors.Transparent;modes.Add(option);
        }
        if(agendaPeriod==Period.Ano)return BuildYear(modes);
        if(agendaPeriod==Period.Dia)return BuildDayGrid(modes);
        var title=Text(TitleCase(calendarMonth.ToString("MMMM yyyy",Finance.Brazilian)),19,Ink,true);
        var previous=Button("‹",()=>MoveMonth(-1),quiet:true); previous.WidthRequest=compact?40:48;previous.FontSize=22;
        var next=Button("›",()=>MoveMonth(1),quiet:true); next.WidthRequest=compact?40:48;next.FontSize=22;
        var today=Button("Hoje",()=>SelectDay(DateOnly.FromDateTime(DateTime.Today)),quiet:true);
        var s=Stack(20,modes,Between(title,Row(0,previous,today,next)),Rule());
        var grid=new Grid { ColumnSpacing=4,RowSpacing=5 };
        for(int i=0;i<7;i++)grid.ColumnDefinitions.Add(new(GridLength.Star));
        grid.RowDefinitions.Add(new(new GridLength(30)));
        var weekdays=new[]{"DOM","SEG","TER","QUA","QUI","SEX","SÁB"};
        for(int i=0;i<7;i++){var l=Text(weekdays[i],9,Dim,true);l.HorizontalTextAlignment=TextAlignment.Center;grid.Add(l,i);}
        var start=calendarMonth.AddDays(-(int)calendarMonth.DayOfWeek);
        for(int row=0;row<6;row++)
        {
            grid.RowDefinitions.Add(new(new GridLength(compact?52:80)));
            for(int col=0;col<7;col++)
            {
                var day=start.AddDays(row*7+col); var isSelected=day==Selected; var current=day.Month==calendarMonth.Month;
                var events=appointments.Where(a=>a.Value.Intersects(day)).ToArray();
                var cell=Button(day.Day.ToString("D2"),()=>SelectDay(day),quiet:true);
                calendarButtons[day]=cell;
                cell.HorizontalOptions=LayoutOptions.Center;cell.VerticalOptions=LayoutOptions.Center;cell.WidthRequest=compact?44:64;cell.HeightRequest=compact?44:64;cell.FontSize=compact?13:17;cell.Padding=0;cell.FontFamily=isSelected?"OpenSansSemibold":"OpenSansRegular";
                cell.BackgroundColor=isSelected?Violet:day==DateOnly.FromDateTime(DateTime.Today)?Raised:Colors.Transparent;
                cell.TextColor=isSelected?CanvasColor:current?Ink:Dim;
                cell.BorderWidth=day==DateOnly.FromDateTime(DateTime.Today)&&!isSelected?1:0;cell.BorderColor=Violet.WithAlpha(.5f);
                SemanticProperties.SetDescription(cell,$"{day:dd/MM/yyyy}, {events.Length} eventos");
                var layer=new Grid();layer.Add(cell);
                if(events.Length>0||BirthdayOn(day).Any())
                {
                    var markers=new HorizontalStackLayout
                    {
                        Spacing=2,HeightRequest=7,HorizontalOptions=LayoutOptions.Center,
                        VerticalOptions=LayoutOptions.Center,TranslationY=compact?14:16,
                        InputTransparent=true
                    };
                    foreach(var kind in events.Select(e=>e.Value.Kind).Distinct().Order())
                    {
                        markers.Add(new Microsoft.Maui.Controls.Shapes.Ellipse
                        {
                            WidthRequest=7,HeightRequest=7,InputTransparent=true,
                            Fill=new SolidColorBrush(KindColor(kind)),
                            Stroke=new SolidColorBrush(CanvasColor),StrokeThickness=1
                        });
                    }
                    if(BirthdayOn(day).Any())markers.Add(new Microsoft.Maui.Controls.Shapes.Ellipse{WidthRequest=7,HeightRequest=7,Fill=new SolidColorBrush(BirthdayColor),Stroke=new SolidColorBrush(CanvasColor),StrokeThickness=1});
                    layer.Add(markers);
                }
                grid.Add(layer,col,row+1);
            }
        }
        grid.SizeChanged+=(_,_)=>
        {
            if(grid.Width<=0)return;
            var size=compact?44:Math.Clamp((grid.Width-grid.ColumnSpacing*6)/7-4,44,64);
            foreach(var button in calendarButtons.Values){button.WidthRequest=size;button.HeightRequest=size;}
        };
        s.Add(grid);s.Add(Rule());
        var legend=new FlexLayout{Wrap=Microsoft.Maui.Layouts.FlexWrap.Wrap,Direction=Microsoft.Maui.Layouts.FlexDirection.Row};
        foreach(var kind in Enum.GetValues<EventKind>()) {var r=Row(6,new BoxView{Color=KindColor(kind),HeightRequest=5,WidthRequest=5,CornerRadius=3,VerticalOptions=LayoutOptions.Center},Text(kind.ToString(),10,Muted));r.Margin=new Thickness(0,0,14,6);legend.Add(r);}
        legend.Add(Legend("Aniversário",BirthdayColor));s.Add(legend);
        s.Add(Text("Selecione um dia para ver seus agendamentos.",11,Dim));
        return Card(s,compact?14:22);
    }
    private View BuildYear(View modes)
    {
     var months=new Grid{ColumnSpacing=12,RowSpacing=12};
     var columns=compact?2:3;
     for(var i=0;i<columns;i++)months.ColumnDefinitions.Add(new(GridLength.Star));
     for(var month=1;month<=12;month++){
      var date=new DateOnly(calendarMonth.Year,month,1);
      var content=Stack(8,Button(TitleCase(date.ToString("MMMM",Finance.Brazilian)),()=>{
       calendarMonth=date;return SelectAgendaPeriod(Period.Mes);
      },quiet:true));
      var days=new Grid{ColumnSpacing=1,RowSpacing=1};
      for(var col=0;col<7;col++)days.ColumnDefinitions.Add(new(GridLength.Star));
      for(var row=0;row<7;row++)days.RowDefinitions.Add(new(GridLength.Auto));
      var labels=new[]{"D","S","T","Q","Q","S","S"};
      for(var col=0;col<7;col++)days.Add(Text(labels[col],9,Dim),col,0);
      for(var d=1;d<=DateTime.DaysInMonth(date.Year,date.Month);d++){
       var day=date.AddDays(d-1);var pos=(int)date.DayOfWeek+d-1;
       var label=Text(d.ToString(),10,day==Selected?Violet:Ink);label.HorizontalTextAlignment=TextAlignment.Center;
       var gesture=new TapGestureRecognizer();gesture.Tapped+=async(_,_)=>await SelectDay(day,showDayGrid:true);label.GestureRecognizers.Add(gesture);
       days.Add(label,pos%7,pos/7+1);
      }
      content.Add(days);var index=month-1;if(index%columns==0)months.RowDefinitions.Add(new(GridLength.Auto));
      months.Add(Card(content,10),index%columns,index/columns);
     }
     return Card(Stack(18,modes,Between(Text(calendarMonth.Year.ToString(),19,Ink,true),Row(4,Button("‹",()=>MoveYear(-1),quiet:true),Button("›",()=>MoveYear(1),quiet:true))),months),16);
    }
    private Task MoveYear(int delta)=>MoveMonth(delta*12);
    private Task MoveMonth(int amount)
    { var next=calendarMonth.AddMonths(amount);if(next.Year is <1900 or >2100)return Task.CompletedTask;calendarMonth=next;RefreshAgendaCalendar();return Task.CompletedTask; }
    private View BuildTimeline(Stored<Appointment>[] today)
    {
        var heading=Stack(4,Text(Selected==DateOnly.FromDateTime(DateTime.Today)?"Hoje":"Agenda do dia",18,Ink,true),Text(TitleCase(Selected.ToString("dddd, dd 'de' MMMM",Finance.Brazilian)),11,Muted));
        var s=Stack(18,Between(heading,Pill($"{today.Length:D2} {(today.Length==1?"evento":"eventos")}",Violet)),Rule());
        var filter=new Picker{Title="Filtrar eventos",ItemsSource=new[]{"Todos os eventos","Atendimento","Compromisso","Folga","Outro"},SelectedIndex=kindFilter is null?0:(int)kindFilter+1,FontSize=12};
        filter.SelectedIndexChanged+=(_,_)=>{kindFilter=filter.SelectedIndex==0?null:(EventKind)(filter.SelectedIndex-1);UpdateAgendaDay();};
        s.Add(filter);
        foreach(var birthday in BirthdayOn(Selected))s.Add(Card(Stack(6,Pill("Aniversário",BirthdayColor),Text(birthday.Name,16,Ink,true),Text("Dia inteiro · não ocupa horários",11,Muted)),14));
        var filtered=today.Where(a=>kindFilter is null||a.Value.Kind==kindFilter).ToArray();
        if(filtered.Length==0&&!BirthdayOn(Selected).Any())
        {
            var empty=Stack(12,Icon("calendar",Violet,40),Text(!HasData?"Seu dia começa aqui":"Um espaço na sua rotina",17,Ink,true),Text(!HasData?"Atualize os dados para visualizar sua agenda.":"Nenhum evento para este dia ou filtro. Que tal planejar seu próximo compromisso?",12,Muted),Button("+  Agendar neste dia",()=>OpenAppointment(),quiet:true));
            empty.Padding=new Thickness(4,24);s.Add(empty);
        }
        foreach(var stored in filtered)
        {
            var a=stored.Value;var color=KindColor(a.Kind);
            var content=Stack(7,Between(Pill(a.Kind.ToString(),color),Button("···",()=>AppointmentActions(stored),quiet:true)),Text(a.Title,16,Ink,true),
                Row(6,Icon("clock",Dim,13),Text($"{a.Start:HH:mm} – {a.End:HH:mm}"+(DateOnly.FromDateTime(a.Start)!=DateOnly.FromDateTime(a.End)?$"  ·  até {a.End:dd/MM}":""),11,Muted)));
            if(!string.IsNullOrWhiteSpace(a.Client))content.Add(Text(a.Client,12,Muted));
            if(!string.IsNullOrWhiteSpace(a.Notes))content.Add(Text(a.Notes,11,Dim));
            if(a.ExpectedCents>0) content.Add(Text(a.PriceFrom?"A partir de "+Finance.Currency(a.ExpectedCents):Finance.Currency(a.ExpectedCents)+" previsto",12,color,true));
            if(entries.Any(e=>e.Value.AppointmentId==a.Id&&e.Value.Kind==EntryKind.Receita))content.Add(Text("Recebimento registrado",12,Mint,true));
            var card=Card(content,16,CanvasColor,Line,12);
            var row=new Grid{ColumnDefinitions=new(){new(new GridLength(3)),new(GridLength.Star)},ColumnSpacing=10};
            row.Add(new BoxView{Color=color,CornerRadius=2,Margin=new Thickness(0,8)});row.Add(card,1);s.Add(row);
        }
        return Card(s,compact?16:22);
    }
    private async Task AppointmentActions(Stored<Appointment> stored)
    {
        var receipt=entries.FirstOrDefault(e=>e.Value.AppointmentId==stored.Value.Id&&e.Value.Kind==EntryKind.Receita);
        var receiptAction=receipt is null?"Lançar recebimento":"Recebimento registrado · editar";
        var actions=new List<string>{"Editar agendamento"};
        var cardId=stored.Snapshot.Valores.Length>2&&stored.Snapshot.Valores[2].ValueKind==System.Text.Json.JsonValueKind.String?stored.Snapshot.Valores[2].GetString():null;
        if(stored.Value.Kind==EventKind.Atendimento)
        {
            if(cardId is not null)actions.Add("Abrir ficha da cliente");
            actions.AddRange([receiptAction,"Cancelar atendimento"]);
        }
        actions.Add("Excluir agendamento");
        var action=await DisplayActionSheetAsync(stored.Value.Title,"Voltar",null,actions.ToArray());
        if(action=="Editar agendamento")await OpenAppointment(stored);
        else if(action=="Abrir ficha da cliente"&&cardId is not null)await Navigation.PushAsync(ClientPages.Edit(client,repository?.EmployeeId,cardId),false);
        else if(action==receiptAction)await OpenEntry(stored.Value);
        else if(action=="Cancelar atendimento")
        {
            if(await DisplayAlertAsync("Cancelar atendimento?","O horário será liberado. O histórico e os lançamentos financeiros serão preservados.","Cancelar atendimento","Manter"))
                await Guard(async()=>{await client.Post<System.Text.Json.JsonElement>("bookings/"+Uri.EscapeDataString(stored.Value.Id)+"/cancel",new{version=stored.Snapshot.Valores[0].GetGuid()});await Reload();await Render();});
        }
        else if(action=="Excluir agendamento")
        {
            if(repository is null){await NeedConnection();return;}
            await Guard(async()=>{
                if(await AccountPages.ConfirmAppointmentDeletion(this,client,stored.Value.Id)){await Reload();await Render();}
            });
        }
    }
    private void RenderFinance()
    {
        var selector=new HorizontalStackLayout{Spacing=4};
        foreach(var (label,p) in new[]{("Dia",Period.Dia),("Mês",Period.Mes),("Ano",Period.Ano)})
        {var b=Button(label,async()=>{financialPeriod=p;await Render();},quiet:true);b.BackgroundColor=p==financialPeriod?Raised:Colors.Transparent;b.TextColor=p==financialPeriod?Ink:Muted;selector.Add(b);}
        var datePicker=new DatePicker{Date=Selected.ToDateTime(TimeOnly.MinValue),Format=financialPeriod==Period.Ano?"yyyy":financialPeriod==Period.Mes?"MMMM yyyy":"dd MMM yyyy",FontSize=12};
        datePicker.DateSelected+=async(_,_)=>{selected=DateOnly.FromDateTime(datePicker.Date??DateTime.Today);calendarMonth=new(selected.Year,selected.Month,1);await Render();};
        body.Add(Between(selector,datePicker));
        var summary=Finance.Summarize(entries.Select(e=>e.Value),Selected,financialPeriod);
        body.Add(StatRow(Stat("Recebimentos",HasData?Finance.Currency(summary.Income):"—","Entradas efetivamente recebidas","arrow",Mint),
            Stat("Despesas",HasData?Finance.Currency(summary.Expense):"—","Saídas registradas no período","down",Coral),
            Stat("Lucro do período",HasData?Finance.Currency(summary.Profit):"—","Seu resultado líquido","chart",summary.Profit<0?Coral:Violet,true)));
        var chartHeading=Stack(4,Text("Seu resultado, em perspectiva",18,Ink,true),Text(PeriodLabel(Selected,financialPeriod),11,Muted));
        var legend=new FlexLayout { WidthRequest=compact?-1:300, Wrap=Microsoft.Maui.Layouts.FlexWrap.Wrap, Direction=Microsoft.Maui.Layouts.FlexDirection.Row };
        foreach(var item in new[]{Legend("Lucro",Violet),Legend("Recebimentos",Mint),Legend("Despesas",Coral)}){item.Margin=new Thickness(0,0,12,4);legend.Add(item);}
        var chartStack=Stack(20,compact?Stack(12,chartHeading,legend):Between(chartHeading,legend),Rule());
        var drawing=new FinancialDrawing(summary.Buckets,HasData);
        var chart=new GraphicsView{Drawable=drawing,HeightRequest=270};
        SemanticProperties.SetDescription(chart,$"Gráfico do período. Recebimentos {Finance.Currency(summary.Income)}. Despesas {Finance.Currency(summary.Expense)}. Lucro {Finance.Currency(summary.Profit)}.");
        chartStack.Add(chart);
        chartStack.Add(Text("O lucro considera somente recebimentos e despesas lançados. Valores previstos não entram neste cálculo.",11,Dim));
        body.Add(Card(chartStack,compact?16:24));
        if(compact||DeviceInfo.Current.Platform==DevicePlatform.Android){drawing.Progress=1;chart.Invalidate();}
        else new Animation(p=>{drawing.Progress=(float)p;chart.Invalidate();},0,1).Commit(chart,"finance-reveal",16,700,Easing.CubicOut);
        var filtered=entries.Where(e=>InPeriod(e.Value.Date)).OrderByDescending(e=>e.Value.Date).ToArray();
        var transactionStack=Stack(18,Between(Stack(4,Text("Movimentações",18,Ink,true),Text("O detalhe de cada entrada e saída.",11,Muted)),Pill($"{filtered.Length} lançamentos",Violet)),Rule());
        if(filtered.Length==0)transactionStack.Add(Stack(10,Text("Nada por aqui, por enquanto.",15,Ink,true),Text("Seus recebimentos e despesas aparecerão neste período assim que forem registrados.",12,Muted)));
        foreach(var stored in filtered)
        {
            var e=stored.Value;var income=e.Kind==EntryKind.Receita;
            var left=Row(12,Card(Icon(income?"arrow":"down",income?Mint:Coral,18),10,(income?Mint:Coral).WithAlpha(.08f),Colors.Transparent,12),Stack(4,Text(e.Description,13,Ink,true),Text($"{e.Date:dd MMM yyyy}  ·  {(e.Automatic?"Recebimento automático":income?"Recebimento":"Despesa")}",10,Dim)));
            var right=Row(8,Text((income?"+ ":"− ")+Finance.Currency(e.Cents),13,income?Mint:Coral,true),Button("···",()=>EntryActions(stored),quiet:true));
            transactionStack.Add(compact?Stack(8,left,right):Between(left,right));transactionStack.Add(Rule());
        }
        body.Add(Card(transactionStack,compact?16:22));
    }
    private bool InPeriod(DateOnly date)=>financialPeriod switch{Period.Dia=>date==Selected,Period.Mes=>date.Year==Selected.Year&&date.Month==Selected.Month,_=>date.Year==Selected.Year};
    private static string PeriodLabel(DateOnly date,Period period)=>period switch{Period.Dia=>date.ToString("dd 'de' MMMM 'de' yyyy",Finance.Brazilian),Period.Mes=>TitleCase(date.ToString("MMMM 'de' yyyy",Finance.Brazilian)),_=>date.Year.ToString()};
    private static View Legend(string name,Color color)=>Row(6,new BoxView{Color=color,HeightRequest=6,WidthRequest=6,CornerRadius=3,VerticalOptions=LayoutOptions.Center},Text(name,10,Muted));
    private static string TitleCase(string value)=>string.IsNullOrEmpty(value)?value:char.ToUpper(value[0],Finance.Brazilian)+value[1..];
    private async Task EntryActions(Stored<MoneyEntry> stored)
    {
        var choice=await DisplayActionSheetAsync(stored.Value.Description,"Voltar",null,"Editar lançamento","Excluir lançamento");
        if(choice=="Editar lançamento"){await EditReceipt(stored);return;}
        if(choice!="Excluir lançamento")return;
        if(repository is null){await NeedConnection();return;}
        if(await DisplayAlertAsync("Excluir lançamento?","O lançamento será removido e o resultado financeiro será recalculado.","Excluir","Manter"))
            await Guard(async()=>{await repository.Delete(stored);await Reload();await Render();});
    }
}

internal sealed class FinancialDrawing(IReadOnlyList<FinancialBucket> buckets,bool connected):IDrawable
{
    public float Progress{get;set;}
    public void Draw(ICanvas c,RectF r)
    {
        if(r.Width<100)return;
        if(connected && buckets.Count==1){DrawDaily(c,r,buckets[0]);return;}
        var left=60f;var top=14f;var bottom=r.Height-34;var width=r.Width-left-12;var height=bottom-top;
        var max=Math.Max(100d,buckets.Max(b=>Math.Max(b.Income,b.Expense)))*1.15;
        var min=Math.Min(0d,buckets.Min(b=>(double)b.Profit))*1.15;
        float Y(double value)=>top+(float)((max-value)/(max-min))*height;
        var zero=Y(0);
        c.FontSize=10;c.FontColor=Dim;c.StrokeSize=1;
        for(int i=0;i<5;i++) {var y=top+height*i/4;c.StrokeColor=Line;c.DrawLine(left,y,r.Width,y);c.DrawString(connected?ShortMoney(max-(max-min)*i/4):"—",0,y-7,52,16,HorizontalAlignment.Left,VerticalAlignment.Center);}
        var n=buckets.Count;var slot=width/Math.Max(n,1);
        for(int i=0;i<n;i++)
        {
            if(n<13||i%5==0||i==n-1){c.FontColor=Dim;var labelX=Math.Clamp(left+slot*(i+.5f)-18,0,r.Width-36);c.DrawString(buckets[i].Label,labelX,bottom+13,36,20,HorizontalAlignment.Center,VerticalAlignment.Center);}
        }
        if(!connected){c.FontColor=Muted;c.FontSize=13;c.DrawString("Atualize os dados para acompanhar a evolução.",left,top+height/2-20,width,40,HorizontalAlignment.Center,VerticalAlignment.Center);return;}
        foreach(var series in new[]{0,1,2})
        {
            var line=new PathF();var area=new PathF();
            for(int i=0;i<n;i++)
            {
                var x=left+slot*(i+.5f);var value=series==0?buckets[i].Income:series==1?buckets[i].Expense:buckets[i].Profit;var y=Y(value*Progress);
                if(i==0){line.MoveTo(x,y);area.MoveTo(x,zero);area.LineTo(x,y);}else{line.LineTo(x,y);area.LineTo(x,y);}
            }
            area.LineTo(left+slot*(n-.5f),zero);area.Close();
            var color=series==0?Mint:series==1?Coral:Violet;
            c.SetFillPaint(new LinearGradientPaint{StartColor=color.WithAlpha(series==2?.17f:.02f),EndColor=color.WithAlpha(0),StartPoint=new Point(0,0),EndPoint=new Point(0,1)},new Rect(left,top,width,height));
            c.FillPath(area);c.StrokeColor=color;c.StrokeSize=series==2?2.8f:1.4f;c.DrawPath(line);
            if(n==1){c.FillColor=color;c.FillCircle(left+slot*.5f,Y((series==0?buckets[0].Income:series==1?buckets[0].Expense:buckets[0].Profit)*Progress),4);}
        }
        if(buckets.All(b=>b.Income==0&&b.Expense==0)) {c.FontColor=Muted;c.FontSize=12;c.DrawString("Nenhuma movimentação neste período",left,top+height/2-15,width,30,HorizontalAlignment.Center,VerticalAlignment.Center);}
    }
    private void DrawDaily(ICanvas c,RectF r,FinancialBucket day)
    {
        var rows=new[]{("Recebimentos",day.Income,Mint),("Despesas",day.Expense,Coral),("Lucro",day.Profit,day.Profit<0?Coral:Violet)};
        var max=Math.Max(1d,rows.Max(x=>Math.Abs((double)x.Item2)));
        for(var i=0;i<rows.Length;i++)
        {
            var (name,value,color)=rows[i];var y=12+i*76;
            c.FontSize=12;c.FontColor=Muted;c.DrawString(name,0,y,r.Width*.5f,22,HorizontalAlignment.Left,VerticalAlignment.Center);
            c.FontColor=color;c.DrawString(Finance.Currency(value),r.Width*.5f,y,r.Width*.5f,22,HorizontalAlignment.Right,VerticalAlignment.Center);
            c.FillColor=Line;c.FillRoundedRectangle(0,y+34,r.Width,10,5);
            c.FillColor=color;var w=(float)(Math.Abs((double)value)/max)*r.Width*Progress;if(w>0)c.FillRoundedRectangle(0,y+34,w,10,5);
        }
    }
    private static string ShortMoney(double cents){var reais=cents/100;return Math.Abs(reais)>=1000?"R$ "+(reais/1000).ToString("0.#",Finance.Brazilian)+" mil":"R$ "+reais.ToString("0",Finance.Brazilian);}
}
