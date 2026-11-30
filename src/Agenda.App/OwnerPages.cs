using System.Text.Json;
using Agenda.Core;
using static Agenda.App.OrbeUi;

namespace Agenda.App;
internal static partial class AccountPages
{
 internal static Page Employees(CloudApi api)
 {
  var page=new CloudFormPage(api,"Equipe e acessos"){ReloadOnReturn=true};
  page.Load=async()=>
  {
   var rows=await api.Get<JsonElement>("owner/employees");var me=await api.Me();page.Fields.Clear();page.Fields.Add(Text("Sua equipe, seus acessos",24,Ink,true));page.Fields.Add(Text("O administrador da empresa gerencia os acessos. Cada profissional configura a própria disponibilidade.",13,Muted));page.Fields.Add(Button("+ Funcionário",async()=>await page.Navigation.PushAsync(NewEmployee(api),false),primary:true));
   page.Fields.Add(Button("Convites e solicitações",async()=>await page.Navigation.PushAsync(Invitations(api),false)));
   page.Fields.Add(Button("Adicionar conta existente",()=>page.Run(async()=>{
    var username=await page.DisplayPromptAsync("Adicionar profissional","Informe o usuário ou e-mail da conta confirmada.");
    if(string.IsNullOrWhiteSpace(username))return;
    await api.Post<JsonElement>("owner/memberships",new{username=username.Trim()});
    await page.Load!();
   })));
   if(api.Business is null or "orbe"&&!rows.EnumerateArray().Any(x=>S(x,"userId")==me.Id))page.Fields.Add(Button("Eu também atendo",()=>page.Run(async()=>{await api.Post<JsonElement>("owner/employees",new{userName="WillianBN",email=me.Email,fullName=me.FullName,password=""});await page.Load!();})));
   foreach(var row in rows.EnumerateArray()){var person=row.Clone();page.Fields.Add(Card(Stack(12,Between(Text(S(person,"displayName"),19,Ink,true),Pill(B(person,"enabled")?"ATIVO":"INATIVO",B(person,"enabled")?Mint:Coral)),Text(S(person,"userName")+" · "+S(person,"email"),12,Muted),Button("Configurar profissional",async()=>await page.Navigation.PushAsync(EditEmployee(api,person),false)))));}
  };return page;
 }
 internal static Page Invitations(CloudApi api)
 {
  var page=new CloudFormPage(api,"Convites e solicitações");
  page.Load=async()=>{
   var invitation=await api.Get<JsonElement>("owner/invitation");
   var requests=await api.Get<JsonElement>("owner/membership-requests");
   page.Fields.Clear();page.Fields.Add(Text("Convide sua equipe",24,Ink,true));
   page.Fields.Add(Text(S(invitation,"code"),18,Mint,true));
   page.Fields.Add(Button("Copiar convite",async()=>await Clipboard.Default.SetTextAsync(S(invitation,"code"))));
   page.Fields.Add(Text("Compartilhe com o profissional. O ingresso depende da sua aprovação.",13,Muted));
   foreach(var request in requests.EnumerateArray()){
    var item=request.Clone();
    page.Fields.Add(Card(Stack(12,Text(S(item,"fullName"),18,Ink,true),Text(S(item,"email"),13,Muted),
     Text(B(item,"emailConfirmed")?"E-mail confirmado":"Aguardando confirmação do e-mail",12,Muted),
     Button("Aprovar",()=>page.Run(async()=>{
      await api.Put<JsonElement>("owner/membership-requests/"+S(item,"id"),new{approve=true});await page.Load!();
     }),primary:true),
     Button("Rejeitar",()=>page.Run(async()=>{
      if(!await page.DisplayAlertAsync("Rejeitar solicitação?","O profissional poderá pedir ingresso novamente.","Rejeitar","Voltar"))return;
      await api.Put<JsonElement>("owner/membership-requests/"+S(item,"id"),new{approve=false});await page.Load!();
     }),danger:true))));
   }
  };return page;
 }
 internal static Page PlatformInvitations(CloudApi api)
 {
  var page=new CloudFormPage(api,"Convites das empresas");
  page.Load=async()=>{
   var businesses=await api.Get<JsonElement>("platform/invitations");page.Fields.Clear();
   foreach(var business in businesses.EnumerateArray()){
    var b=business.Clone();
    page.Fields.Add(Card(Stack(12,Text(S(b,"name"),19,Ink,true),Text(S(b,"slug"),13,Muted),Text(S(b,"code"),14,Mint),
     Button("Gerar novo código",()=>page.Run(async()=>{
      if(!await page.DisplayAlertAsync("Trocar código?","O código anterior deixará de aceitar novas solicitações. Solicitações já recebidas continuarão aguardando análise.","Trocar","Voltar"))return;
      await api.Post<JsonElement>("platform/invitations/"+I(b,"id")+"/rotate",new{});await page.Load!();
     })))));
   }
  };return page;
 }
 private static Page NewEmployee(CloudApi api)
 {
  var page=new CloudFormPage(api,"Novo funcionário");Entry name=Input("Nome completo"),user=Input("Ex.: maria.silva"),email=Input("E-mail do profissional"),password=Input("Senha inicial");email.Keyboard=Keyboard.Email;password.IsPassword=true;password.MaxLength=256;
  page.Fields.Add(Stack(18,Text("Crie um acesso pessoal",24,Ink,true),Field("Nome",name),Field("Usuário",user),Field("E-mail",email),Field("Senha inicial",password,"Pelo menos 10 caracteres, com letras maiúsculas, minúsculas e números. Forneça a senha diretamente ao profissional."),Button("Criar funcionário",()=>page.Run(async()=>{await api.Post<JsonElement>("owner/employees",new{fullName=Required(name,"o nome"),userName=Required(user,"o usuário"),email=Required(email,"o e-mail"),password=Required(password,"a senha inicial")});password.Text="";await Back(page);}),primary:true)));return page;
 }
 private static Page EditEmployee(CloudApi api,JsonElement person)
 {
  var page=new CloudFormPage(api,"Configurar profissional");page.Load=async()=>
  {
   Entry name=Input("Nome público",S(person,"displayName"));var enabled=new Switch{IsToggled=B(person,"enabled")};
   page.Fields.Add(Stack(14,Text(S(person,"userName"),23,Ink,true),Field("Nome exibido às clientes",name),Between(Text("Profissional ativo",13,Muted),enabled)));
   page.Fields.Add(Text("Desativar o acesso não cancela reservas existentes. Confira a agenda antes de reorganizar os atendimentos.",12,Muted));page.Fields.Add(Button("Salvar profissional",()=>page.Run(async()=>{await api.Put<JsonElement>("owner/employees/"+S(person,"id"),new{version=S(person,"version"),displayName=Required(name,"o nome"),enabled=enabled.IsToggled});await Back(page);}),primary:true));
   page.Fields.Add(Button("Remover da empresa",()=>page.Run(async()=>{
    if(!await page.DisplayAlertAsync("Remover da empresa?","A conta pessoal e os agendamentos da empresa serão preservados. A vaga ficará disponível.","Remover","Voltar"))return;
    await api.Delete("owner/memberships/"+S(person,"id"),new{version=S(person,"version")});
    await Back(page);
   }),danger:true));
   if((api.Business is null or "orbe")&&S(person,"userName")!="WillianBN")page.Fields.Add(Button("Redefinir senha",async()=>await page.Navigation.PushAsync(ResetEmployee(api,S(person,"id")),false)));
  };return page;
 }
 private static Page ResetEmployee(CloudApi api,string id)
 {
  var page=new CloudFormPage(api,"Redefinir acesso");var password=Input("Nova senha");password.IsPassword=true;password.MaxLength=256;page.Fields.Add(Stack(18,Text("Defina uma nova senha",23,Ink,true),Field("Senha",password,"As sessões anteriores serão encerradas."),Button("Redefinir senha",()=>page.Run(async()=>{await api.Post<JsonElement>("owner/employees/"+id+"/password",new{password=Required(password,"a nova senha")});password.Text="";await Back(page);}),primary:true)));return page;
 }
 internal static Page Services(CloudApi api,string? initialEmployee=null)
 {
  string? selectedEmployee=initialEmployee;var page=new CloudFormPage(api,"Serviços"){ReloadOnReturn=true};page.Load=async()=>
  {
   var profile=await api.Me();var people=await api.Get<CloudEmployee[]>("team/employees");page.Fields.Clear();page.Fields.Add(Text(profile.Owner?"Serviços dos profissionais":"Meus serviços",24,Ink,true));
   if(people.Length==0){page.Fields.Add(Text("Cadastre um profissional na seção Equipe para começar.",14,Muted));return;}
   var picker=People(people,selectedEmployee??profile.EmployeeId??people[0].Id);if(profile.Owner)page.Fields.Add(Field("Profissional",picker));var host=Stack(16);page.Fields.Add(host);
   page.Fields.Add(Button("+ Categoria",()=>page.Run(async()=>{var name=await page.DisplayPromptAsync("Nova categoria","Informe o nome da categoria.");if(!string.IsNullOrWhiteSpace(name))await api.Post<JsonElement>("team/categories?employeeId="+Uri.EscapeDataString(Picked(picker)),new{name});})));
   async Task Render(){var employee=Picked(picker);selectedEmployee=employee;var catalog=await api.Get<JsonElement>("team/services?employeeId="+Uri.EscapeDataString(employee));host.Children.Clear();host.Add(Button("Gerenciar categorias",async()=>await page.Navigation.PushAsync(Categories(api,employee),false)));host.Add(Button("+ Serviço",async()=>await page.Navigation.PushAsync(EditService(api,employee),false),primary:true));
    foreach(var record in catalog.EnumerateArray()){var item=record.Clone();host.Add(Card(Stack(12,Between(Text(S(item,"name"),19,Ink,true),Pill(B(item,"enabled")?"ATIVO":"INDISPONÍVEL",B(item,"enabled")?Mint:Muted)),Text($"{ServiceDuration.Format(I(item,"durationMinutes"))} · {(B(item,"priceFrom")?"A partir de ":"")}{Finance.Currency(item.GetProperty("priceCents").GetInt64())}",13,Muted),Button("Editar serviço",async()=>await page.Navigation.PushAsync(EditService(api,employee,item),false)),Button("Excluir serviço",()=>page.Run(async()=>{if(!await page.DisplayAlertAsync("Excluir serviço?","Ele sairá do catálogo deste profissional. Agendamentos e valores anteriores serão preservados.","Excluir","Manter"))return;await api.Delete("team/services/"+S(item,"id")+"?employeeId="+Uri.EscapeDataString(employee),new{version=S(item,"version")});await Render();}),danger:true))));}
    if(!catalog.EnumerateArray().Any())host.Add(Text("Crie seu primeiro serviço para disponibilizá-lo às clientes.",14,Muted));
   }
   picker.SelectedIndexChanged+=async(_,_)=>await page.Run(Render);await Render();
  };return page;
 }
 private static Page EditService(CloudApi api,string employee,JsonElement? item=null)
 {
  var page=new CloudFormPage(api,item is null?"Novo serviço":"Editar serviço");Entry name=Input("Nome do serviço",item is null?"":S(item.Value,"name")),price=Input("0,00",item is null?"0,00":(item.Value.GetProperty("priceCents").GetInt64()/100m).ToString("F2",Finance.Brazilian));price.Keyboard=Keyboard.Numeric;var duration=new ServiceDurationEditor(item is null?60:I(item.Value,"durationMinutes"));var enabled=new Switch{IsToggled=item is null||B(item.Value,"enabled")};
  CloudCategory[] categories=[];
  var category=new Picker{ItemsSource=new[]{"Sem categoria"},SelectedIndex=0};
  page.Load=async()=>{categories=await api.Get<CloudCategory[]>("team/categories?employeeId="+Uri.EscapeDataString(employee));category.ItemsSource=new[]{"Sem categoria"}.Concat(categories.Select(c=>c.Name)).ToArray();category.SelectedIndex=item is {} row&&row.TryGetProperty("categoryId",out var id)&&id.ValueKind==JsonValueKind.String?Array.FindIndex(categories,c=>c.Id==id.GetString())+1:0;};
  var priceMode=new Picker{ItemsSource=new[]{"Preço fixo","A partir de"},SelectedIndex=item is not null&&B(item.Value,"priceFrom")?1:0};
  page.Fields.Add(Stack(18,Field("Serviço",name),Field("Categoria",category),duration,Field("Tipo de preço",priceMode),Field("Preço · R$",price),Between(Text("Disponível para reservar",13,Muted),enabled),Text("O serviço pertence ao profissional selecionado. Alterar o catálogo não modifica reservas existentes.",12,Muted),Button("Salvar serviço",()=>page.Run(async()=>{var input=new{name=Required(name,"o nome"),durationMinutes=duration.Minutes,priceCents=Finance.ParseCents(price.Text??""),priceFrom=priceMode.SelectedIndex==1,categoryId=category.SelectedIndex>0?categories[category.SelectedIndex-1].Id:null,enabled=enabled.IsToggled,version=item is null?null:S(item.Value,"version")};var path="team/services"+(item is null?"":"/"+S(item.Value,"id"))+"?employeeId="+Uri.EscapeDataString(employee);if(item is null)await api.Post<JsonElement>(path,input);else await api.Put<JsonElement>(path,input);await Back(page);}),primary:true)));return page;
 }
 internal static Page Categories(CloudApi api,string employee)
 {
  var page=new CloudFormPage(api,"Categorias"){ReloadOnReturn=true};
  var query="?employeeId="+Uri.EscapeDataString(employee);
  page.Load=async()=>{
   var rows=await api.Get<CloudCategory[]>("team/categories"+query);page.Fields.Clear();
   page.Fields.Add(Text("Categorias deste profissional",24,Ink,true));
   page.Fields.Add(Button("+ Categoria",()=>page.Run(async()=>{
    var name=await page.DisplayPromptAsync("Nova categoria","Nome da categoria");
    if(string.IsNullOrWhiteSpace(name))return;
    await api.Post<JsonElement>("team/categories"+query,new{name});await page.Load!();
   })));
   foreach(var row in rows)page.Fields.Add(Card(Stack(12,Text(row.Name,18,Ink,true),
    Button("Editar",()=>page.Run(async()=>{
     var name=await page.DisplayPromptAsync("Editar categoria","Nome da categoria",initialValue:row.Name);
     if(string.IsNullOrWhiteSpace(name))return;
     await api.Put<JsonElement>("team/categories/"+row.Id+query,new{name,expectedName=row.Name});await page.Load!();
    })),
    Button("Excluir",()=>page.Run(async()=>{
     if(!await page.DisplayAlertAsync("Excluir categoria?","Os serviços vinculados ficarão sem categoria.","Excluir","Manter"))return;
     await api.Delete("team/categories/"+row.Id+query,new{name=row.Name});await page.Load!();
    }),danger:true))));
   if(rows.Length==0)page.Fields.Add(Text("Crie a primeira categoria para organizar os serviços.",14,Muted));
  };return page;
 }
 private sealed record CloudCategory(string Id,string Name);
 internal static Page PlatformDirectory(CloudApi api,Func<string,Task> open)
 {
  var page=new CloudFormPage(api,"Empresas"){ReloadOnReturn=true};
  page.Load=async()=>{
   var companies=await api.Get<DirectoryCompany[]>("platform/businesses");
   var search=Input("Buscar empresa");
   var list=Stack(10);
   void Render()
   {
    list.Children.Clear();
    var names=companies.Where(x=>x.Name.Contains(search.Text?.Trim()??"",StringComparison.OrdinalIgnoreCase));
    foreach(var company in names)
    {
     var show=new Switch{IsToggled=company.ListedInDirectory};
     SemanticProperties.SetDescription(show,"Mostrar "+company.Name+" na busca de empresas");
     var version=company.Version;
     list.Add(Card(Stack(8,Text(company.Name,17,Ink,true),Text("/"+company.Slug,13,Muted),
      Button("Abrir empresa",()=>open(company.Slug)),
      Button("Editar nome e endereço",async()=>await page.Navigation.PushAsync(EditDirectoryCompany(api,company with{Version=version}),false)),
      Button("Consultar registros",async()=>await page.Navigation.PushAsync(CompanyRecords(api,company,open),false)),
      Field("Mostrar na busca de empresas",show),Button("Salvar visibilidade",()=>page.Run(async()=>{
       var saved=await api.Put<DirectorySaved>("platform/businesses/"+company.Id+"/visibility",new{version,listed=show.IsToggled});
       version=saved.Version;
       await page.DisplayAlertAsync("Empresas","Visibilidade atualizada.","OK");
      })))));
    }
    if(list.Children.Count==0)list.Add(Text("Nenhuma empresa encontrada.",14,Muted));
   }
   search.TextChanged+=(_,_)=>Render();
   Render();
   page.Fields.Clear();
   page.Fields.Add(Button("Cadastrar empresa",async()=>await page.Navigation.PushAsync(EditDirectoryCompany(api,null),false),primary:true));
   page.Fields.Add(Button("Concessões profissionais",async()=>await page.Navigation.PushAsync(ComplimentaryAccess(api),false)));
   page.Fields.Add(Stack(14,Field("Buscar empresa",search),list));
  };
  return page;
 }
 private sealed record DirectoryCompany(int Id,string Name,string Slug,bool ListedInDirectory,Guid Version);
 private sealed record DirectorySaved(Guid Version,bool ListedInDirectory);
 private static Page EditDirectoryCompany(CloudApi api,DirectoryCompany? company)
 {
  var page=new CloudFormPage(api,company is null?"Cadastrar empresa":"Editar empresa");
  var name=Input("Nome",company?.Name);
  var slug=Input("Endereço",company?.Slug);
  var owner=Input("Usuário ou e-mail");
  page.Fields.Add(Field("Nome da empresa",name));
  page.Fields.Add(Field("Endereço público",slug));
  if(company is null)page.Fields.Add(Field("Administrador com conta confirmada",owner));
  page.SetActions("Salvar empresa",async()=>{
   var title=Required(name,"o nome");
   var address=Required(slug,"o endereço");
   if(company is null)
    await api.Post<JsonElement>("platform/businesses",new{name=title,slug=address,ownerUsername=Required(owner,"o administrador")});
   else
    await api.Put<JsonElement>("platform/businesses/"+company.Id,new{company.Version,name=title,slug=address});
   await Back(page);
  });
  return page;
 }
 private sealed record CompanyRecord(string Id,string Name,string? EmployeeId,string? ClientId,string? ServiceId,
  string? RecordId,string? ActorId,string? Fields,DateTimeOffset? OccurredAt);
 private static Page CompanyRecords(CloudApi api,DirectoryCompany company,Func<string,Task> open)
 {
  var page=new CloudFormPage(api,"Registros da empresa"){ReloadOnReturn=true};
  var scoped=api.InBusiness(company.Slug);
  string[] kinds=["accounts","employees","services","clients","appointments","audit"];
  var type=new Picker{ItemsSource=new[]{"Contas","Profissionais","Serviços","Fichas","Agendamentos","Histórico de alterações"},SelectedIndex=0};
  var search=Input("Nome ou identificador");
  var results=Stack(10);
  var offset=0;
  async Task Read()
  {
   var kind=kinds[type.SelectedIndex];
   var path=$"platform/records/{kind}?businessId={company.Id}&offset={offset}&q={Uri.EscapeDataString(search.Text??"")}";
   var records=await api.Get<CompanyRecord[]>(path);
   results.Children.Clear();
   foreach(var record in records.Take(50))
   {
    var card=Stack(8,Text(record.Name,16,Ink,true),Text(record.Id,12,Muted),
     Button("Ver detalhes",async()=>{
      var details=new[]{("Profissional",record.EmployeeId),("Conta",record.ClientId),("Serviço",record.ServiceId),
       ("Registro",record.RecordId),("Autor",record.ActorId),("Campos",record.Fields),("Data",record.OccurredAt?.ToLocalTime().ToString("dd/MM/yyyy HH:mm"))}
       .Where(x=>x.Item2 is not null).Select(x=>x.Item1+" · "+x.Item2);
      await page.DisplayAlertAsync(record.Name,string.Join("\n",details.DefaultIfEmpty("Nenhum vínculo exibido.")),"OK");
     }));
    if(kind=="accounts")card.Add(Button("Editar conta",async()=>
     await page.Navigation.PushAsync(EditPlatformAccount(api,company,record),false)));
    if(kind=="employees")card.Add(Button("Configurar profissional",()=>page.Run(async()=>{
     var data=await scoped.Get<JsonElement>("owner/employees");
     var employee=data.EnumerateArray().SingleOrDefault(x=>S(x,"id")==record.Id);
     if(employee.ValueKind==JsonValueKind.Undefined)throw new ArgumentException("Profissional indisponível. Atualize os registros.");
     await page.Navigation.PushAsync(EditEmployee(scoped,employee),false);
    })));
    if(kind=="services")card.Add(Button("Abrir catálogo",async()=>
     await page.Navigation.PushAsync(Services(scoped,record.EmployeeId),false)));
    if(kind=="clients")card.Add(Button("Abrir ficha",()=>page.Run(async()=>{
     await scoped.ConfigureZone();
     await page.Navigation.PushAsync(ClientPages.Edit(scoped,record.EmployeeId,record.Id),false);
    })));
    if(kind=="appointments")card.Add(Button("Excluir agendamento",()=>page.Run(async()=>{
     if(await ConfirmAppointmentDeletion(page,scoped,record.Id))await Read();
    }),danger:true));
    results.Add(Card(card));
   }
   if(records.Length==0)results.Add(Text("Nenhum registro encontrado.",14,Muted));
   if(offset>0)results.Add(Button("Página anterior",()=>page.Run(async()=>{offset-=50;await Read();})));
   if(records.Length>50)results.Add(Button("Próxima página",()=>page.Run(async()=>{offset+=50;await Read();})));
  }
  page.Fields.Add(Stack(12,Text(company.Name,19,Ink,true),Field("Tipo de registro",type),
   Field("Busca",search),Button("Buscar",()=>page.Run(async()=>{offset=0;await Read();}),primary:true),
   Button("Abrir equipe",async()=>await page.Navigation.PushAsync(Employees(scoped),false),quiet:true),
   Button("Abrir gestão da empresa",()=>open(company.Slug)),results));
  type.SelectedIndexChanged+=async(_,_)=>await page.Run(async()=>{offset=0;await Read();});
  page.Load=Read;
  return page;
 }
 private static Page EditPlatformAccount(CloudApi api,DirectoryCompany company,CompanyRecord record)
 {
  var page=new CloudFormPage(api,"Conta Orbe");
  var path="platform/accounts/"+Uri.EscapeDataString(record.Id);
  page.Load=async()=>{
   var account=await api.Get<JsonElement>(path);
   var email=S(account,"email");
   page.Fields.Add(Text(email,16,Ink,true));
   page.Fields.Add(Text(B(account,"emailConfirmed")?"E-mail confirmado":"E-mail aguardando confirmação",13,Muted));
   if(B(account,"protectedAccount"))return;
   var name=Input("Nome completo",S(account,"fullName"));
   var active=new Switch{IsToggled=B(account,"active")};
   page.Fields.Add(Field("Nome",name));
   page.Fields.Add(Field("Conta ativa",active));
   page.SetActions("Salvar conta",async()=>{
    if(!active.IsToggled&&B(account,"active")&&!await page.DisplayAlertAsync("Desativar conta Orbe?",
      "A pessoa perderá o acesso a todos os seus espaços e poderá ter a conta reativada depois.","Desativar","Voltar"))return;
    await api.Put<JsonElement>(path+"?businessId="+company.Id,new{fullName=Required(name,"o nome"),active=active.IsToggled,version=S(account,"version")});
    await Back(page);
   });
  };
  return page;
 }
 private sealed record ComplimentaryGrant(int Id,string FullName,string? Email,bool Active,Guid Version);
 private static Page ComplimentaryAccess(CloudApi api)
 {
  const string path="platform/complimentary-access";
  var page=new CloudFormPage(api,"Concessões profissionais");
  page.Load=async()=>{
   var grants=await api.Get<ComplimentaryGrant[]>(path);
   var username=Input("Usuário ou e-mail");
   page.Fields.Clear();
   page.Fields.Add(Card(Stack(12,Field("Conta confirmada",username),
    Button("Conceder acesso gratuito",()=>page.Run(async()=>{
     await api.Post<JsonElement>(path,new{username=Required(username,"o usuário ou e-mail")});
     await page.Load!();
    }),primary:true))));
   var name=Input("Nome completo");
   var email=Input("E-mail");email.Keyboard=Keyboard.Email;
   page.Fields.Add(Card(Stack(12,Field("Nome da pessoa convidada",name),Field("E-mail",email),
    Button("Enviar convite profissional",()=>page.Run(async()=>{
     await api.Post<JsonElement>(path+"/invite",new{fullName=Required(name,"o nome"),email=Required(email,"o e-mail")});
     await page.DisplayAlertAsync("Concessões profissionais","Convite enviado por e-mail.","OK");
     await page.Load!();
    })))));
   foreach(var grant in grants)
   {
    var action=grant.Active?"Revogar":"Reativar";
    page.Fields.Add(Card(Stack(10,Text(grant.FullName,17,Ink,true),Text(grant.Email??"",13,Muted),
     Text(grant.Active?"Ativa":"Revogada",13,Muted),Button(action,()=>page.Run(async()=>{
      if(!await page.DisplayAlertAsync(action+" concessão?",grant.FullName,action,"Voltar"))return;
      await api.Put<JsonElement>(path+"/"+grant.Id,new{grant.Version,active=!grant.Active});
      await page.Load!();
     }),danger:grant.Active))));
   }
  };
  return page;
 }
 internal static Page OnlineBooking(CloudApi api,string? employeeId)
 {
  var page=new CloudFormPage(api,"Reservas online");
  var query=string.IsNullOrEmpty(employeeId)?"":"?employeeId="+Uri.EscapeDataString(employeeId);
  page.Load=async()=>{
   var data=await api.Get<JsonElement>("team/booking-rules"+query);
   var availability=new Switch{IsToggled=B(data,"acceptsOnlineBookings")};
   SemanticProperties.SetDescription(availability,"Disponível para receber agendamentos online");
   var gap=Input("0",I(data,"appointmentGapMinutes").ToString());
   var cancellation=Input("Usar regra padrão",SNumber(data,"cancellationNoticeHours"));
   var reschedule=Input("Usar regra da empresa",SNumber(data,"rescheduleNoticeHours"));
   foreach(var field in new[]{gap,cancellation,reschedule})field.Keyboard=Keyboard.Numeric;
   page.Fields.Children.Clear();
   page.Fields.Add(Card(Stack(16,Field("Receber novas reservas online",availability),
    Field("Pausa entre atendimentos · minutos",gap,"Use 0 para deixar os horários consecutivos."),
    Field("Antecedência para cancelar · horas",cancellation,"Deixe em branco para usar o prazo padrão do Orbe."),
    Field("Antecedência para remarcar · horas",reschedule,"Deixe em branco para usar o prazo da empresa."))));
   page.SetActions("Salvar regras",async()=>{
    await api.Put<JsonElement>("team/booking-rules"+query,new{version=S(data,"version"),enabled=availability.IsToggled,
     appointmentGapMinutes=Number(gap,"a pausa em minutos"),
     cancellationNoticeHours=string.IsNullOrWhiteSpace(cancellation.Text)?(int?)null:Number(cancellation,"o prazo para cancelar"),
     rescheduleNoticeHours=string.IsNullOrWhiteSpace(reschedule.Text)?(int?)null:Number(reschedule,"o prazo para remarcar")});
    await Back(page);
   });
  };
  return page;

  static string? SNumber(JsonElement data,string name)=>data.TryGetProperty(name,out var value)&&value.ValueKind==JsonValueKind.Number?value.GetInt32().ToString():null;
 }
 internal static Page Settings(CloudApi api)
 {
  var page=new CloudFormPage(api,"Regras e reservas online");page.Load=async()=>
  {
   var data=await api.Get<JsonElement>("owner/settings");Entry name=Input("Seu estabelecimento",S(data,"name"));Entry step=Input("15",I(data,"slotMinutes").ToString()),lead=Input("120",I(data,"leadMinutes").ToString()),horizon=Input("60",I(data,"horizonDays").ToString()),cancel=Input("24",I(data,"cancellationHours").ToString());foreach(var e in new[]{step,lead,horizon,cancel})e.Keyboard=Keyboard.Numeric;
   var imported=new CheckBox{IsChecked=B(data,"importCompleted"),Color=Violet};var open=new Switch{IsToggled=B(data,"publicBookingOpen")};var zones=new[]{"America/Sao_Paulo","America/Manaus","America/Rio_Branco","America/Noronha"}.Append(S(data,"timeZoneId")).Distinct().ToArray();var zone=new Picker{ItemsSource=zones,SelectedIndex=Array.IndexOf(zones,S(data,"timeZoneId"))};
   page.Fields.Add(Stack(18,Field("Nome do estabelecimento",name),Field("Intervalo entre horários · minutos",step),Field("Antecedência mínima · minutos",lead),Field("Agenda disponível · dias",horizon),Field("Antecedência para remarcar · horas",cancel),Field("Fuso do estabelecimento",zone),Row(8,imported,Text("Conferi a importação dos dados antigos, ou não há dados para importar.",12,Muted)),Between(Text("Abrir reservas públicas",14,Ink,true),open),Text("Configure profissionais, serviços e jornadas. Atribua os agendamentos importados antes de abrir o site para reservas.",12,Muted),Button("Salvar configurações",()=>page.Run(async()=>{await api.Put<JsonElement>("owner/settings",new{version=S(data,"version"),name=Required(name,"o nome"),slotMinutes=Number(step,"o intervalo"),leadMinutes=Number(lead,"a antecedência"),horizonDays=Number(horizon,"o horizonte"),cancellationHours=Number(cancel,"o prazo"),timeZoneId=(string)zone.SelectedItem,importCompleted=imported.IsChecked,publicBookingOpen=open.IsToggled});await api.ConfigureZone();await Back(page);}),primary:true)));};return page;
 }
 internal static Page Import(CloudApi api)
 {
  var page=new CloudFormPage(api,"Importar e atribuir histórico");page.Fields.Add(Stack(16,Text("Seu histórico, preservado",24,Ink,true),Text("A importação mantém IDs, valores e vínculos. Os registros entram sem profissional para sua conferência; nomes antigos não criam contas de cliente.",13,Muted)));
#if WINDOWS
  page.Fields.Add(Button("Selecionar banco Orbe no computador",()=>page.Run(async()=>
  {
   var picked=await FilePicker.Default.PickAsync(new PickOptions{PickerTitle="Selecione apenas o banco SQLite dedicado do Orbe"});if(picked is null)return;
   var result=await Task.Run(()=>global::Orbe.Import.LegacyExport.Export(picked.FullPath,Path.Combine(FileSystem.AppDataDirectory,"migrations")));
   await page.DisplayAlertAsync("Backup criado","A cópia de segurança e o arquivo de importação foram salvos em:\n"+Path.GetDirectoryName(result.BackupPath),"Continuar");
   await using var stream=File.OpenRead(result.JsonPath);await Preview(stream);
  }),primary:true));
#else
  page.Fields.Add(Text("Use o Orbe no Windows para gerar a cópia do banco Nexus. Aqui você pode importar um JSON já exportado.",12,Muted));
#endif
  page.Fields.Add(Button("Selecionar arquivo de importação JSON",()=>page.Run(async()=>{var file=await FilePicker.Default.PickAsync(new PickOptions{PickerTitle="Selecione o JSON exportado pelo Orbe"});if(file is null)return;await using var stream=await file.OpenReadAsync();await Preview(stream);})));page.Fields.Add(Button("Atribuir registros aos profissionais",async()=>await page.Navigation.PushAsync(Assignments(api),false)));
  async Task Preview(Stream stream)
  {
   using var document=await JsonDocument.ParseAsync(stream);var data=document.RootElement.Clone();if(data.GetRawText().Length>2*1024*1024)throw new ArgumentException("O arquivo é extenso demais para a importação direta. Entre em contato para migrar um histórico maior.");var preview=await api.Post<JsonElement>("owner/import/preview",data);
   var summary=$"{I(preview,"appointments")} agendamentos e {I(preview,"entries")} lançamentos.\nReceitas: {Finance.Currency(preview.GetProperty("income").GetInt64())}\nDespesas: {Finance.Currency(preview.GetProperty("expense").GetInt64())}";
   if(B(preview,"alreadyImported")){await page.DisplayAlertAsync("Arquivo já importado",summary+"\nNão serão criadas duplicatas.","Entendi");return;}
   if(await page.DisplayAlertAsync("Importar os dados conferidos?",summary+"\nNenhum dado do banco original será alterado.","Importar","Cancelar")){await api.Post<JsonElement>("owner/import/commit",data);await page.DisplayAlertAsync("Histórico importado","Atribua os agendamentos aos profissionais antes de abrir as reservas públicas.","Continuar");await page.Navigation.PushAsync(Assignments(api),false);}
  }
  return page;
 }
 private static Page Assignments(CloudApi api)
 {
  var page=new CloudFormPage(api,"Conferir atribuições"){ReloadOnReturn=true};page.Load=async()=>
  {
   var data=await api.Get<JsonElement>("owner/import/unassigned");var people=await Active(api);page.Fields.Clear();page.Fields.Add(Text("Cada registro no lugar certo",23,Ink,true));var count=0;
   foreach(var record in data.GetProperty("appointments").EnumerateArray()){var item=record.Clone();var picker=People(people);page.Fields.Add(Card(Stack(14,Text(S(item,"title"),18,Ink,true),Text(clientDate(item),12,Muted),Field("Profissional",picker),Button("Atribuir agendamento",()=>page.Run(async()=>{await api.Post<JsonElement>("owner/import/appointments/"+Uri.EscapeDataString(S(item,"id"))+"/assign",new{employeeId=Picked(picker),version=S(item,"version")});await page.Load!();}),primary:true))));count++;}
   foreach(var record in data.GetProperty("entries").EnumerateArray()){var item=record.Clone();var picker=People(people);page.Fields.Add(Card(Stack(14,Text(S(item,"description"),18,Ink,true),Text(Finance.Currency(item.GetProperty("cents").GetInt64())+" · avulso sem atribuição",12,Muted),Field("Profissional",picker),Button("Atribuir lançamento",()=>page.Run(async()=>{await api.Post<JsonElement>("owner/import/entries/"+Uri.EscapeDataString(S(item,"id"))+"/assign",new{employeeId=Picked(picker),version=S(item,"version")});await page.Load!();})))));count++;}
   if(count==0)page.Fields.Add(Text("Nenhum registro aguardando atribuição.",14,Mint));
   string clientDate(JsonElement item)=>api.Local(item.GetProperty("start").GetDateTimeOffset()).ToString("dd/MM/yyyy HH:mm");
  };return page;
 }
}
