using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Orbe.Server;

namespace Orbe.Server.Checks;
internal static class ChecksMain
{
 static int checks;
 const string Password="SyntheticPassword123";
 static void Check(bool yes,string label){if(!yes)throw new Exception(label);checks++;Console.WriteLine("PASS "+label);}
 static async Task<JsonElement> Send(HttpClient c,HttpMethod method,string path,object? body=null,int expected=200,string? key=null)
 {
  using var request=new HttpRequestMessage(method,path);if(body is not null)request.Content=JsonContent.Create(body);if(key is not null)request.Headers.Add("Idempotency-Key",key);
  using var response=await c.SendAsync(request);if((int)response.StatusCode!=expected)throw new Exception($"{method} {path.Split('?')[0]}: esperado {expected}, recebido {(int)response.StatusCode}.");
  // CookieContainer uses the machine clock, while the API tests use a fixed clock.
  // Retain the issued session explicitly so cookie tests also run after that fixture date.
  if(path=="/api/v1/auth/login"&&response.IsSuccessStatusCode&&response.Headers.TryGetValues("Set-Cookie",out var cookies)){
   var session=cookies.First(x=>x.StartsWith("Orbe.Session=",StringComparison.Ordinal)).Split(';')[0];
   c.DefaultRequestHeaders.Remove("Cookie");c.DefaultRequestHeaders.TryAddWithoutValidation("Cookie",session);
  }
  if(response.StatusCode==HttpStatusCode.NoContent)return default;var text=await response.Content.ReadAsStringAsync();return string.IsNullOrWhiteSpace(text)?default:JsonDocument.Parse(text).RootElement.Clone();
 }
 static Task<JsonElement> Get(HttpClient c,string path)=>Send(c,HttpMethod.Get,path);
 static string Id(JsonElement row)=>row.GetProperty("id").GetString()!;
 static object Version(JsonElement row)=>new{version=row.GetProperty("version").GetString()};
 static DateTimeOffset At(int h,int m=0)=>new(2026,11,2,h,m,0,TimeSpan.FromHours(-3));
 public static async Task Main()
 {
  if(Environment.GetCommandLineArgs().Contains("--identity-only")){await IdentityChecks.Verify();return;}
  Check(await ProxyChecks.Verify(true),"Proxy explícito fornece IP real e HTTPS ao limitador");
  Check(await ProxyChecks.Verify(false),"Remetente não confiável não forja IP nem protocolo");
  Check(await ProxyChecks.Verify(true,true),"Somente último salto confiável é aceito no cabeçalho encaminhado");
  var connection=Environment.GetEnvironmentVariable("ORBE_TEST_DATABASE")??throw new Exception("Configure ORBE_TEST_DATABASE para o PostgreSQL isolado.");
  var cs=new NpgsqlConnectionStringBuilder(connection);
  if(cs.Host!="127.0.0.1"||cs.Port!=55439||cs.Database!="orbe_cloud_test")throw new Exception("Os testes exigem o banco local exclusivo orbe_cloud_test na porta 55439.");
  await using(var reset=new NpgsqlConnection(connection)){await reset.OpenAsync();await using var cmd=new NpgsqlCommand("DROP SCHEMA public CASCADE; CREATE SCHEMA public",reset);await cmd.ExecuteNonQueryAsync();}
  using var factory=new OrbeFactory(connection);
  var anonymous=factory.CreateClient();
  using(var cacheResponse=await anonymous.GetAsync("/api/v1/public/info"))Check(cacheResponse.Headers.CacheControl?.NoStore==true,"Respostas da API não ficam no cache compartilhado do navegador");
  Check((await Get(anonymous,"/health")).GetProperty("status").GetString()=="ready","Health verifica conexão real ao PostgreSQL");
  var closed=await Get(anonymous,"/api/v1/public/info");Check(!closed.GetProperty("publicBookingOpen").GetBoolean(),"Reservas públicas fechadas por padrão");
  async Task<HttpClient> Login(string name)
  {
   var client=factory.CreateClient(new(){HandleCookies=false});var result=await Send(client,HttpMethod.Post,"/api/v1/auth/token",new{login=name,password=Password});client.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",result.GetProperty("accessToken").GetString());return client;
  }
  var owner=await Login("WillianBN");
  // Identity must report the actual rejected field rather than blaming every failure on the password.
  var validStaffPassword=Environment.GetEnvironmentVariable("ORBE_QA_STAFF_PASSWORD")??"483927Senha.";
  var createdStaff=await Send(owner,HttpMethod.Post,"/api/v1/owner/employees",new{userName="valid.staff",email="valid.staff@example.test",fullName="Profissional Validação",password=validStaffPassword});
  Check(!string.IsNullOrWhiteSpace(Id(createdStaff)),"Senha válida com números, maiúscula, minúsculas e símbolo cria funcionário");
  var staffSession=await Send(anonymous,HttpMethod.Post,"/api/v1/auth/token",new{login="valid.staff",password=validStaffPassword});
  Check(staffSession.GetProperty("profile").GetProperty("roles").EnumerateArray().Any(x=>x.GetString()=="Staff"),"Funcionário criado consegue autenticar com a mesma senha");
  var invalidUser=await Send(owner,HttpMethod.Post,"/api/v1/owner/employees",new{userName="Nome Com Espaço",email="invalid.user@example.test",fullName="Nome Com Espaço",password=validStaffPassword},400);
  Check(invalidUser.GetProperty("message").GetString()!.Contains("usuário")&&!invalidUser.GetProperty("message").GetString()!.Contains("A senha"),"Usuário inválido recebe orientação de usuário, não de senha");
  var invalidPassword=await Send(owner,HttpMethod.Post,"/api/v1/owner/employees",new{userName="short.password",email="short.password@example.test",fullName="Senha Curta",password="Abc1"},400);
  Check(invalidPassword.GetProperty("message").GetString()!.Contains("10 caracteres"),"Senha curta recebe a regra correta");
  var shared=await Get(anonymous,"/api/v1/public/connection");var instance=shared.GetProperty("instanceId").GetGuid();
  Check(instance!=Guid.Empty&&shared.GetProperty("apiUrl").GetString()=="http://localhost","Conexão central tem identidade persistida do banco");
  await Send(anonymous,HttpMethod.Put,"/api/v1/owner/connection",new{version=shared.GetProperty("version").GetGuid(),apiUrl="http://localhost"},401);
  var sharedSaved=await Send(owner,HttpMethod.Put,"/api/v1/owner/connection",new{version=shared.GetProperty("version").GetGuid(),apiUrl="http://localhost"});
  await Send(owner,HttpMethod.Put,"/api/v1/owner/connection",new{version=shared.GetProperty("version").GetGuid(),apiUrl="http://localhost"},409);Check(true,"Conexão global exige autenticação e recusa gravação concorrente desatualizada");
  await Send(owner,HttpMethod.Put,"/api/v1/owner/connection",new{version=sharedSaved.GetProperty("version").GetGuid(),apiUrl="http://169.254.169.254"},400);
  await Send(owner,HttpMethod.Put,"/api/v1/owner/connection",new{version=sharedSaved.GetProperty("version").GetGuid(),apiUrl="https://different.discloud.dev"},409);Check(true,"Conexão recusa endereço privado e destino com banco diferente");
  factory.Probe.Result=instance;
  var moved=await Send(owner,HttpMethod.Put,"/api/v1/owner/connection",new{version=sharedSaved.GetProperty("version").GetGuid(),apiUrl="https://same.discloud.dev"});
  Check((await Get(anonymous,"/api/v1/public/connection")).GetProperty("apiUrl").GetString()=="https://same.discloud.dev","Alteração Owner é central e aparece a todos, sem preferências locais");
  await Send(owner,HttpMethod.Put,"/api/v1/owner/connection",new{version=moved.GetProperty("version").GetGuid(),apiUrl="http://localhost"});
  var person1=await Send(owner,HttpMethod.Post,"/api/v1/owner/employees",new{userName="staff1",email="staff1@example.test",fullName="Profissional Um",password=Password});
  var person2=await Send(owner,HttpMethod.Post,"/api/v1/owner/employees",new{userName="staff2",email="staff2@example.test",fullName="Profissional Dois",password=Password});
  var e1=Id(person1);var e2=Id(person2);var staff1=await Login("staff1");var staff2=await Login("staff2");
  await Send(staff1,HttpMethod.Put,"/api/v1/owner/connection",new{version=Guid.NewGuid(),apiUrl="http://localhost"},403);Check(true,"Funcionário não altera conexão central mesmo chamando a API diretamente");
  await Send(staff1,HttpMethod.Post,"/api/v1/owner/employees",new{userName="intruder",email="x@example.test",fullName="X",password=Password},403);Check(true,"Funcionário não cria outras contas da equipe");
  var service=await Send(owner,HttpMethod.Post,"/api/v1/owner/services",new{name="Atendimento",durationMinutes=60,priceCents=10000,enabled=true});var serviceId=Id(service);
  async Task<JsonElement> SetEmployee(string id,JsonElement row,bool enabled=true)=>await Send(owner,HttpMethod.Put,$"/api/v1/owner/employees/{id}",new{version=row.GetProperty("version").GetString(),displayName=id==e1?"Profissional Um":"Profissional Dois",enabled,services=new[]{serviceId}});
  person1=await SetEmployee(e1,person1);person2=await SetEmployee(e2,person2);
  object[] week=[new{day=1,window=new{startMinute=540,endMinute=720}},new{day=1,window=new{startMinute=780,endMinute=1080}}];
  async Task<JsonElement> SetHours(HttpClient client,string id,object[] weekly)
  {var row=await Get(client,$"/api/v1/team/hours?employeeId={id}");return await Send(client,HttpMethod.Put,$"/api/v1/team/hours?employeeId={id}",new{version=row.GetProperty("version").GetString(),weekly,exceptions=Array.Empty<object>()});}
  await SetHours(staff1,e1,week);await SetHours(staff2,e2,week);Check(true,"Cada funcionário define sua jornada sem aprovação");
  await Send(staff1,HttpMethod.Get,$"/api/v1/team/hours?employeeId={e2}",expected:403);Check(true,"Funcionário não consulta jornada privada de outro");
  var ownHours=await Get(staff1,$"/api/v1/team/hours?employeeId={e1}");
  await Send(staff1,HttpMethod.Put,$"/api/v1/team/hours?employeeId={e2}",new{version=ownHours.GetProperty("version").GetString(),weekly=week,exceptions=Array.Empty<object>()},403);Check(true,"Funcionário não altera jornada de outro");
  async Task<HttpClient> Client(string name)
  {
   var address=name+"@example.test";
   await Send(anonymous,HttpMethod.Post,"/api/v1/auth/register",new{fullName=name,email=address,phone="11999990000",birthDate="2000-01-01",password=Password,role="Owner",employeeId=e1},202);
   await Send(anonymous,HttpMethod.Post,"/api/v1/auth/token",new{login=address,password=Password},403);
   if(name=="cliente1")
   {
    using var browser=factory.CreateClient();
    await Send(browser,HttpMethod.Post,"/api/v1/auth/resend",new{},401);
    async Task Csrf(){
     browser.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
     browser.DefaultRequestHeaders.Add("X-CSRF-TOKEN",(await Get(browser,"/api/v1/auth/csrf")).GetProperty("token").GetString());
    }
    await Csrf();
    await Send(browser,HttpMethod.Post,"/api/v1/auth/login",new{login=address,password=Password});
    await Csrf();
    await Send(browser,HttpMethod.Get,"/api/v1/bookings/mine",expected:403);
    await Send(browser,HttpMethod.Get,"/api/v1/notifications",expected:403);
    await Send(browser,HttpMethod.Post,"/api/v1/auth/resend",new{email="other@example.test"});
    Check(factory.Mail.Items.Last().To==address,"Reenvio autenticado usa somente o e-mail da sessão com acesso restrito");
   }
   var mail=factory.Mail.Items.Last(x=>x.To==address);var url=new Uri(mail.Body[(mail.Body.IndexOf("http",StringComparison.Ordinal))..]);
   Check(url.Host=="agendaorbe.com.br","Confirmação usa domínio público próprio sem alterar descoberta da API");
   await Send(anonymous,HttpMethod.Post,"/api/v1/auth/confirm"+url.Query,new{});
   var client=await Login(address);var me=await Get(client,"/api/v1/auth/me");Check(me.GetProperty("roles").EnumerateArray().Single().GetString()=="Client","Confirmação de e-mail e papel Client fixado no servidor: "+name);return client;
  }
  const string categoryPath="/api/v1/team/categories";
  var ownCategory=await Send(staff1,HttpMethod.Post,categoryPath,new{name="Cabelo"});
  var otherCategory=await Send(staff2,HttpMethod.Post,categoryPath,new{name="Cabelo"});
  Check(Id(ownCategory)!=Id(otherCategory),"Profissionais da mesma empresa criam categorias independentes com o mesmo nome");
  Check(Id((await Get(staff1,categoryPath)).EnumerateArray().Single())==Id(ownCategory),"Profissional lista somente as suas categorias");
  Check(Id((await Get(owner,categoryPath+"?employeeId="+e2)).EnumerateArray().Single())==Id(otherCategory),"Administrador lista as categorias do profissional selecionado");
  await Send(staff1,HttpMethod.Post,categoryPath+"?employeeId="+e2,new{name="Outra"},403);
  await Send(staff1,HttpMethod.Get,categoryPath+"?employeeId="+e2,expected:403);
  await Send(staff1,HttpMethod.Post,"/api/v1/team/services",new{name="Inválido",durationMinutes=30,priceCents=100,enabled=true,categoryId=Id(otherCategory)},400);
  var client1=await Client("cliente1");var client2=await Client("cliente2");
  await Send(staff1,HttpMethod.Post,"/api/v1/platform/businesses",new{name="Estúdio QA",slug="studio-qa",ownerUsername="staff1"},403);
  await Send(owner,HttpMethod.Post,"/api/v1/platform/businesses",new{name="Estúdio QA",slug="studio-qa",ownerUsername="staff1"});
  staff1.DefaultRequestHeaders.Add("X-Orbe-Business","studio-qa");
  var secondEmployees=await Get(staff1,"/api/v1/owner/employees");
  var secondEmployee=Id(secondEmployees.EnumerateArray().Single());
  Check(secondEmployee!=e1,"A mesma conta tem um vínculo independente na segunda empresa");
  var inherited=await Get(staff1,"/api/v1/public/services?employeeId="+secondEmployee);
  Check(inherited.GetArrayLength()==1&&Id(inherited[0])!=serviceId,"Novo vínculo copia o catálogo para a empresa com IDs próprios");
  await Send(staff1,HttpMethod.Put,$"/api/v1/owner/employees/{secondEmployee}",new{displayName="Profissional Um QA",enabled=true,version=secondEmployees[0].GetProperty("version").GetGuid()});
  Check((await Get(staff1,"/api/v1/team/services?employeeId="+secondEmployee)).GetArrayLength()==1,"Editar profissional sem a lista preserva o catálogo");
  await Send(staff1,HttpMethod.Get,"/api/v1/team/hours?employeeId="+e1,expected:400);
  await Send(staff1,HttpMethod.Get,"/api/v1/owner/connection",expected:404);
  var category=await Send(staff1,HttpMethod.Post,"/api/v1/team/categories",new{name="Cabelo"});
  var secondaryService=await Send(staff1,HttpMethod.Post,"/api/v1/team/services?employeeId="+secondEmployee,new{name="Corte QA",durationMinutes=30,priceCents=2000,enabled=true,categoryId=Id(category)});
  var secondCatalog=await Get(staff1,"/api/v1/public/services?employeeId="+secondEmployee);
  Check(secondCatalog.EnumerateArray().Single(x=>Id(x)==Id(secondaryService)).GetProperty("categoryName").GetString()=="Cabelo","Catálogo público usa a categoria da empresa selecionada");
  staff1.DefaultRequestHeaders.Remove("X-Orbe-Business");
  await Send(staff1,HttpMethod.Post,"/api/v1/team/services?employeeId="+e1,new{name="Inválido",durationMinutes=30,priceCents=100,enabled=true,categoryId=Id(category)},400);
  Check(!(await Get(anonymous,"/api/v1/public/employees")).EnumerateArray().Any(x=>Id(x)==secondEmployee),"Equipe de outra empresa fica fora do catálogo padrão");
  Check((await Get(staff1,"/api/v1/businesses/mine")).GetArrayLength()==2,"O mesmo login lista os dois espaços de trabalho");
  staff1.DefaultRequestHeaders.Add("X-Orbe-Business","studio-qa");
  await SetHours(staff1,secondEmployee,week);
  var secondSettings=await Get(staff1,"/api/v1/owner/settings");
  await Send(staff1,HttpMethod.Put,"/api/v1/owner/settings",new{version=secondSettings.GetProperty("version").GetGuid(),name="Estúdio QA",
   importCompleted=true,publicBookingOpen=true,slotMinutes=15,leadMinutes=120,horizonDays=60,cancellationHours=24,timeZoneId="America/Sao_Paulo"});
  staff1.DefaultRequestHeaders.Remove("X-Orbe-Business");
  client1.DefaultRequestHeaders.Add("X-Orbe-Business","studio-qa");
  factory.Clock.Now=At(12).AddDays(-1);
  var studio=(await Get(owner,"/api/v1/platform/businesses")).EnumerateArray().Single(x=>x.GetProperty("slug").GetString()=="studio-qa");
  var studioId=studio.GetProperty("id").GetInt32();
  var visibilityPath=$"/api/v1/platform/businesses/{studioId}/visibility";
  await Send(staff1,HttpMethod.Put,visibilityPath,new{version=studio.GetProperty("version").GetGuid(),listed=false},403);
  var hiddenStudio=await Send(owner,HttpMethod.Put,visibilityPath,new{version=studio.GetProperty("version").GetGuid(),listed=false});
  Check(!(await Get(anonymous,"/api/v1/public/businesses?q=studio-qa")).EnumerateArray().Any(),"Empresa oculta sai da busca");
  Check((await Get(client1,"/api/v1/public/info")).GetProperty("publicBookingOpen").GetBoolean(),"O endereço direto mantém as reservas abertas");
  await Send(owner,HttpMethod.Put,visibilityPath,new{version=hiddenStudio.GetProperty("version").GetGuid(),listed=true});
  staff1.DefaultRequestHeaders.Add("X-Orbe-Business","studio-qa");
  var onlinePath=$"/api/v1/team/online-booking?employeeId={secondEmployee}";
  await Send(staff1,HttpMethod.Put,onlinePath,new{enabled=false});
  Check(!(await Get(client1,"/api/v1/public/employees")).EnumerateArray().Any(x=>Id(x)==secondEmployee),"Profissional indisponível sai da lista pública");
  await Send(client1,HttpMethod.Post,"/api/v1/bookings",new{employeeId=secondEmployee,serviceId=Id(secondaryService),start=At(9)},404,key:"blocked-online");
  Check(!(await Get(staff1,$"/api/v1/team/hours?employeeId={secondEmployee}")).GetProperty("acceptsOnlineBookings").GetBoolean(),"Equipe mantém acesso à jornada");
  await Send(staff1,HttpMethod.Put,onlinePath,new{enabled=true});
  staff1.DefaultRequestHeaders.Remove("X-Orbe-Business");
  var nextDay=await Send(client1,HttpMethod.Post,"/api/v1/bookings",new{employeeId=secondEmployee,serviceId=Id(secondaryService),start=At(9)},key:"next-day-studio");
  var bookingCardId=nextDay.GetProperty("clientCardId").GetString()!;
  Check(!string.IsNullOrWhiteSpace(bookingCardId),"Primeira reserva cria ficha vinculada à agenda");
  staff1.DefaultRequestHeaders.Add("X-Orbe-Business","studio-qa");
  var cardView=await Get(staff1,$"/api/v1/team/clients/{bookingCardId}");
  Check(cardView.GetProperty("history").EnumerateArray().Any(x=>Id(x)==Id(nextDay)),"Histórico da ficha inclui a reserva");
  await Send(staff1,HttpMethod.Put,$"/api/v1/team/clients/{bookingCardId}",new{name="Nome de atendimento",phone="11999990000",observations="Nota interna QA",version=cardView.GetProperty("card").GetProperty("version").GetGuid()});
  var contactView=await Get(staff1,$"/api/v1/team/clients/{bookingCardId}");
  Check(contactView.GetProperty("accountContact").GetProperty("name").GetString()!="Nome de atendimento"&&
   contactView.GetProperty("card").GetProperty("name").GetString()=="Nome de atendimento","Os dados da conta ficam disponíveis para preencher a ficha explicitamente");
  var directoryResults=await Get(staff1,"/api/v1/team/client-directory?q=0000");
  var directoryEntry=directoryResults.EnumerateArray().Single(x=>x.GetProperty("name").GetString()=="Nome de atendimento");
  Check(directoryEntry.GetProperty("phoneEnding").GetString()=="0000"&&directoryEntry.EnumerateObject().Count()==2,
   "Busca interna retorna somente nome e final do telefone");
  var manual=await Send(staff1,HttpMethod.Post,"/api/v1/team/clients",new{employeeId=secondEmployee,name="Cliente sem conta",workplace="Local sintético"});
  await Send(staff1,HttpMethod.Post,"/api/v1/team/clients",new{employeeId=secondEmployee,name="Cliente arquivada de teste",archived=true});
  const string clientDirectoryPath="/api/v1/team/client-directory";
  var firstPage=await Get(staff1,clientDirectoryPath+"?offset=0&limit=1");
  var nextPage=await Get(staff1,clientDirectoryPath+"?offset=1&limit=1");
  Check(firstPage.GetArrayLength()==1&&firstPage[0].GetProperty("name").GetString()=="Cliente sem conta"&&
   nextPage.GetArrayLength()==1&&nextPage[0].GetProperty("name").GetString()=="Nome de atendimento"&&
   nextPage[0].EnumerateObject().Count()==2&&(await Get(staff1,clientDirectoryPath+"?offset=2&limit=1")).GetArrayLength()==0,
   "Diretório da empresa lista fichas ativas em páginas ordenadas e preserva o resumo do contato");
  await Send(client1,HttpMethod.Get,clientDirectoryPath+"?offset=0&limit=1",expected:403);
  await Send(staff1,HttpMethod.Get,clientDirectoryPath+"?offset=0&q=z",expected:400);
  var secondScope=await Get(owner,clientDirectoryPath+"?offset=0");
  Check(!secondScope.EnumerateArray().Any(row=>row.GetProperty("name").GetString()=="Nome de atendimento"),
   "A listagem sem filtro continua isolada por empresa");
  var archivedDirectory=await Get(staff1,clientDirectoryPath+"?offset=0&limit=1&archived=true&q=arquivada");
  Check(archivedDirectory.GetArrayLength()==1&&archivedDirectory[0].GetProperty("name").GetString()=="Cliente arquivada de teste"&&
   archivedDirectory[0].EnumerateObject().Count()==2&&(await Get(owner,clientDirectoryPath+"?offset=0&archived=true&q=arquivada")).GetArrayLength()==0,
   "O filtro do diretório encontra fichas arquivadas na empresa com o mesmo resumo de contato");
  var ownDirectoryCard=await Send(staff2,HttpMethod.Post,"/api/v1/team/clients",new{name="Homônima diretório QA",phone="11999992420"});
  var otherDirectoryCard=await Send(owner,HttpMethod.Post,"/api/v1/team/clients",new{employeeId=e1,name="Homônima diretório QA",phone="11999992420"});
  var cardsInCompany=clientDirectoryPath+"?q=2420&includeCards=true";
  var ownView=await Get(staff2,cardsInCompany);
  var ownerView=await Get(owner,cardsInCompany);
  Check(ownView.GetArrayLength()==1&&ownView[0].EnumerateObject().Count()==2&&
   ownerView.EnumerateArray().Select(card=>card.GetProperty("cardId").GetString()).ToHashSet().SetEquals([Id(ownDirectoryCard),Id(otherDirectoryCard)]),
   "Somente a administração recebe fichas editáveis no diretório e distingue homônimas");
  Check((await Get(staff2,$"/api/v1/team/clients/{Id(ownDirectoryCard)}")).GetProperty("card").GetProperty("name").GetString()=="Homônima diretório QA",
   "A consulta do diretório não altera o acesso do profissional às próprias fichas");
  await Send(staff2,HttpMethod.Get,$"/api/v1/team/clients/{Id(otherDirectoryCard)}",expected:403);
  var editableArchived=await Get(staff1,clientDirectoryPath+"?offset=0&archived=true&q=arquivada&includeCards=true");
  Check(editableArchived[0].GetProperty("cardId").ValueKind==JsonValueKind.String,"Uma ficha arquivada pode ser aberta por quem a gerencia");
  await Send(staff1,HttpMethod.Post,"/api/v1/team/appointments",new{employeeId=secondEmployee,clientCardId=Id(manual),serviceId="invalid-qa",title="Atendimento manual QA",start=At(17),end=At(17,30),expectedCents=0},400);
  var manualBooking=await Send(staff1,HttpMethod.Post,"/api/v1/team/appointments",new{employeeId=secondEmployee,clientCardId=Id(manual),serviceId=Id(secondaryService),title="Atendimento manual QA",start=At(17),end=At(17,30),expectedCents=0});
  Check(manualBooking.GetProperty("clientCardId").GetString()==Id(manual)&&manualBooking.GetProperty("clientId").ValueKind==JsonValueKind.Null&&
   manualBooking.GetProperty("serviceId").GetString()==Id(secondaryService),"Atendimento manual mantém ficha e serviço vinculados sem criar conta");
  await Send(staff1,HttpMethod.Delete,$"/api/v1/team/appointments/{Id(manualBooking)}",Version(manualBooking),204);
  var suggestionPath=$"/api/v1/team/appointments/suggestion?employeeId={secondEmployee}&durationMinutes=30&from=2026-11-02";
  await Send(staff1,HttpMethod.Put,onlinePath,new{enabled=false});
  factory.Clock.Now=At(8,50);
  var slot=(await Get(staff1,suggestionPath)).GetProperty("slot");
  Check(slot.GetProperty("start").GetDateTimeOffset()==At(9,30)&&slot.GetProperty("end").GetDateTimeOffset()==At(10),
   "Horário manual usa jornada, fuso e duração, pula reserva existente e independe da abertura e antecedência públicas");
  await Send(staff1,HttpMethod.Get,suggestionPath.Replace("durationMinutes=30","durationMinutes=0"),expected:400);
  var tooLong=(await Get(staff1,suggestionPath.Replace("durationMinutes=30","durationMinutes=1440"))).GetProperty("slot");
  Check(tooLong.ValueKind==JsonValueKind.Null,"Sugestão vazia quando a duração não cabe na jornada");
  await Send(client1,HttpMethod.Get,suggestionPath,expected:403);
  await Send(staff1,HttpMethod.Put,onlinePath,new{enabled=true});
  factory.Clock.Now=At(12).AddDays(-1);
  var walkInPath=$"/api/v1/team/appointments?employeeId={secondEmployee}";
  var publicSlotsPath=$"/api/v1/public/availability?employeeId={secondEmployee}&serviceId={Id(secondaryService)}&from=2026-11-02";
  async Task<DateTimeOffset[]> PublicStarts()=> (await Get(client1,publicSlotsPath)).GetProperty("days")[0].GetProperty("slots")
   .EnumerateArray().Select(x=>x.GetProperty("start").GetDateTimeOffset()).ToArray();
  DateTimeOffset[] overlappingSlots=[At(14,45),At(15),At(15,15),At(15,30)];
  Check(overlappingSlots.All((await PublicStarts()).Contains),"Horários livres exibidos antes do agendamento manual");
  const string walkInPhone="(11) 90000-1111";
  var walkInRequest=new{id=Guid.NewGuid().ToString("N"),employeeId=secondEmployee,legacyClient="Cliente sem conta",
   manualClientPhone=walkInPhone,title="Serviço avulso QA",start=At(15),end=At(15,45),expectedCents=4500,priceFrom=true};
  var walkIn=await Send(staff1,HttpMethod.Post,"/api/v1/team/appointments",walkInRequest);
  var availableWhileBooked=await PublicStarts();
  Check(!overlappingSlots.Any(availableWhileBooked.Contains)&&availableWhileBooked.Contains(At(14,30))&&availableWhileBooked.Contains(At(15,45)),
   "O agendamento manual retira todo período sobreposto e mantém os horários adjacentes");
  await Send(client1,HttpMethod.Post,"/api/v1/bookings",new{employeeId=secondEmployee,serviceId=Id(secondaryService),start=At(15,30)},409,key:"walk-in-overlap");
  var retry=await Send(staff1,HttpMethod.Post,"/api/v1/team/appointments",walkInRequest);
  var walkInRow=(await Get(staff1,walkInPath)).EnumerateArray().Single(x=>Id(x)==Id(walkIn));
  var cardsWithName=await Get(staff1,$"/api/v1/team/clients?employeeId={secondEmployee}&q=Cliente%20sem%20conta");
  var unaffectedCard=await Get(staff1,$"/api/v1/team/clients/{Id(manual)}");
  Check(Id(retry)==Id(walkIn)&&walkInRow.GetProperty("clientCardId").ValueKind==JsonValueKind.Null&&
   walkInRow.GetProperty("clientId").ValueKind==JsonValueKind.Null&&walkInRow.GetProperty("serviceId").ValueKind==JsonValueKind.Null&&
   walkInRow.GetProperty("manualClientPhone").GetString()==walkInPhone&&cardsWithName.GetArrayLength()==1&&
   unaffectedCard.GetProperty("history").GetArrayLength()==0&&unaffectedCard.GetProperty("card").GetProperty("phone").ValueKind==JsonValueKind.Null,
   "Nome e telefone avulsos ficam no agendamento, inclusive quando já há ficha com o mesmo nome");
  await Send(staff1,HttpMethod.Post,"/api/v1/team/appointments",walkInRequest with{manualClientPhone="11900001112"},409);
  var walkInItemPath=$"/api/v1/team/appointments/{Id(walkIn)}";
  var oldClientEdit=new{employeeId=secondEmployee,walkInRequest.legacyClient,walkInRequest.title,walkInRequest.start,walkInRequest.end,
   walkInRequest.expectedCents,walkInRequest.priceFrom,version=walkIn.GetProperty("version").GetGuid()};
  var oldClientResult=await Send(staff1,HttpMethod.Put,walkInItemPath,oldClientEdit);
  var cleared=await Send(staff1,HttpMethod.Put,walkInItemPath,new{oldClientEdit.employeeId,oldClientEdit.legacyClient,oldClientEdit.title,
   oldClientEdit.start,oldClientEdit.end,oldClientEdit.expectedCents,oldClientEdit.priceFrom,
   version=oldClientResult.GetProperty("version").GetGuid(),updateManualClientPhone=true});
  Check(oldClientResult.GetProperty("manualClientPhone").GetString()==walkInPhone&&cleared.GetProperty("manualClientPhone").ValueKind==JsonValueKind.Null,
   "Versões antigas preservam o telefone avulso e o formulário novo pode removê-lo");
  await Send(staff1,HttpMethod.Post,$"/api/v1/bookings/{Id(walkIn)}/cancel",Version(cleared),204);
  Check(overlappingSlots.All((await PublicStarts()).Contains),"Cancelar o agendamento manual devolve o período à disponibilidade");
  await Send(staff1,HttpMethod.Delete,walkInItemPath,Version(await Get(staff1,walkInItemPath)),204);
  staff1.DefaultRequestHeaders.Remove("X-Orbe-Business");
  await Send(staff1,HttpMethod.Get,$"/api/v1/team/appointments/suggestion?employeeId={e2}&durationMinutes=30",expected:403);
  await Send(staff1,HttpMethod.Get,$"/api/v1/team/clients/{bookingCardId}",expected:404);
  await Send(client1,HttpMethod.Get,$"/api/v1/team/clients/{bookingCardId}",expected:403);
  await Send(client1,HttpMethod.Get,"/api/v1/team/client-directory?q=0000",expected:403);
  Check((await Get(staff1,"/api/v1/team/client-directory?q=Nome%20de%20atendimento")).GetArrayLength()==0,"Busca de clientes respeita o espaço da empresa");
  Check(!(await Get(client1,"/api/v1/bookings/mine?business=studio-qa")).GetRawText().Contains("Nota interna QA"),"Observações ficam fora das respostas para cliente");
  Check((await Get(client1,"/api/v1/bookings/mine?business=studio-qa")).EnumerateArray().Single().GetProperty("businessName").GetString()=="Estúdio QA","Filtro lista apenas as reservas da empresa escolhida");
  Check((await Get(client2,"/api/v1/bookings/mine?business=studio-qa")).GetArrayLength()==0,"Filtro de empresa não expõe reservas de outra cliente");
  factory.Clock.Now=At(14).AddDays(-1).AddSeconds(1);
  await Send(client1,HttpMethod.Post,$"/api/v1/bookings/{Id(nextDay)}/cancel",Version(nextDay),409);
  factory.Clock.Now=At(14).AddDays(-1);
  await Send(client1,HttpMethod.Post,$"/api/v1/bookings/{Id(nextDay)}/cancel",Version(nextDay),204);
  client1.DefaultRequestHeaders.Remove("X-Orbe-Business");
  Check((await Get(client1,"/api/v1/notifications")).GetProperty("items").EnumerateArray().Any(n=>n.GetProperty("appointmentId").GetString()==Id(nextDay)&&n.GetProperty("business").GetString()=="studio-qa"&&n.GetProperty("kind").GetString()=="Cancellation"),"Cliente recebe cancelamento na caixa mesmo fora da empresa selecionada");
  staff1.DefaultRequestHeaders.Add("X-Orbe-Business","studio-qa");
  Check((await Get(staff1,"/api/v1/notifications")).GetProperty("items").EnumerateArray().Any(x=>x.GetProperty("kind").GetString()=="Cancellation"),"Atendimento de amanhã aceita cancelamento até duas horas e avisa a profissional");
  await Send(staff1,HttpMethod.Delete,$"/api/v1/team/appointments/{Id(nextDay)}",new{version=(await Get(client1,"/api/v1/bookings/mine?business=studio-qa")).EnumerateArray().Single().GetProperty("version").GetGuid()},204);
  staff1.DefaultRequestHeaders.Remove("X-Orbe-Business");
  factory.Clock.Now=At(6);
  await Send(owner,HttpMethod.Put,"/api/v1/support",new{whatsApp="5511999990000",email="support@example.test"});
  await Send(staff1,HttpMethod.Put,"/api/v1/support",new{whatsApp="5511999990001"},403);
  Check((await Get(client1,"/api/v1/support")).GetProperty("whatsApp").GetString()=="5511999990000","Contato de suporte é compartilhado e somente Owner pode editar");
  await Send(client1,HttpMethod.Put,"/api/v1/auth/booking-username",new{username="Cliente.QA"});
  await Send(client2,HttpMethod.Put,"/api/v1/auth/booking-username",new{username="cliente.qa"},409);
  var lookup=await Get(staff1,$"/api/v1/team/recurring/client?employeeId={e1}&username=CLIENTE.QA");
  Check(lookup.GetProperty("fullName").GetString()=="cliente1"&&!lookup.TryGetProperty("email",out _),"Busca por usuário único ignora capitalização e protege o e-mail");
  var recurring=new{seriesId=Guid.NewGuid(),employeeId=e1,title="Série de teste",kind="Atendimento",clientUsername="cliente.qa",
   notes="Sintético",firstDate="2026-12-02",startTime="10:00:00",endTime="11:00:00",everyWeeks=2,count=3,expectedCents=1000};
  await Send(staff1,HttpMethod.Post,"/api/v1/team/recurring",recurring);
  await Send(staff1,HttpMethod.Post,"/api/v1/team/recurring",recurring);
  var recurringBookings=await Get(client1,"/api/v1/bookings/mine");
  Check(recurringBookings.EnumerateArray().Count(x=>x.GetProperty("title").GetString()=="Série de teste")==3,"Série quinzenal chega à cliente sem duplicar na repetição");
  var recurringNotices=await Get(client1,"/api/v1/notifications");
  Check(recurringNotices.GetProperty("items").EnumerateArray().Any(x=>x.GetProperty("subject").GetString()=="Série de teste"&&x.GetProperty("clientPhone").ValueKind==JsonValueKind.Null),"Cliente recebe a notificação da série sem telefone de terceiros");
  var staffNotices=await Get(staff1,"/api/v1/notifications");
  Check(staffNotices.GetProperty("items").EnumerateArray().Any(x=>x.GetProperty("subject").GetString()=="Série de teste"&&x.GetProperty("clientPhone").GetString()=="11999990000"),"Equipe autorizada vê o WhatsApp associado à notificação");
  await Send(staff1,HttpMethod.Post,"/api/v1/team/recurring",recurring with{seriesId=Guid.NewGuid()},409);
  foreach(var item in recurringBookings.EnumerateArray())
   await Send(staff1,HttpMethod.Delete,$"/api/v1/team/appointments/{Id(item)}",Version(item),204);
  var daily=await Send(staff1,HttpMethod.Post,"/api/v1/team/recurring",new{
   recurring.employeeId,recurring.title,recurring.kind,recurring.clientUsername,recurring.notes,recurring.startTime,recurring.endTime,
   recurring.expectedCents,seriesId=Guid.NewGuid(),firstDate="2026-12-07",everyDays=15,count=2,notifyUnavailable=true});
  Check(daily.GetProperty("pending").GetInt32()==1,"Intervalo de 15 dias coloca a terça fora da jornada em revisão");
  var review=(await Get(staff1,"/api/v1/notifications")).GetProperty("items").EnumerateArray().Single(x=>x.GetProperty("kind").GetString()=="Review");
  var pendingId=review.GetProperty("appointmentId").GetString();
  Check(review.GetProperty("occurrenceStart").GetDateTimeOffset()==new DateTimeOffset(2026,12,22,13,0,0,TimeSpan.Zero),"A ocorrência mantém o horário local após 15 dias");
  Check(!(await Get(client1,"/api/v1/bookings/mine")).EnumerateArray().Any(x=>Id(x)==pendingId),"Cliente só vê a ocorrência depois da remarcação");
  var pendingOccurrence=(await Get(staff1,"/api/v1/team/appointments")).EnumerateArray().Single(x=>Id(x)==pendingId);
  var move=new{recurring.employeeId,recurring.title,recurring.notes,recurring.expectedCents,
   version=pendingOccurrence.GetProperty("version").GetGuid(),clientId=pendingOccurrence.GetProperty("clientId").GetString(),
   start="2026-12-21T13:00:00Z",end="2026-12-21T14:00:00Z"};
  await Send(staff1,HttpMethod.Put,$"/api/v1/team/appointments/{pendingId}",move with{start="2026-12-22T13:00:00Z",end="2026-12-22T14:00:00Z"},409);
  await Send(staff1,HttpMethod.Put,$"/api/v1/team/appointments/{pendingId}",move);
  Check((await Get(client1,"/api/v1/bookings/mine")).EnumerateArray().Any(x=>Id(x)==pendingId&&x.GetProperty("status").GetString()=="Confirmed"),"Remarcação dentro da jornada confirma a ocorrência para a cliente");
  foreach(var item in (await Get(client1,"/api/v1/bookings/mine")).EnumerateArray())
   await Send(staff1,HttpMethod.Delete,$"/api/v1/team/appointments/{Id(item)}",Version(item),204);
  const string fixedPath="/api/v1/team/recurring";
  var linkedSeries=new{seriesId=Guid.NewGuid(),employeeId=secondEmployee,title="Série com ficha e catálogo",
   kind="Atendimento",clientCardId=bookingCardId,serviceId=Id(secondaryService),firstDate="2026-12-07",
   startTime="10:30:00",endTime="11:00:00",everyDays=1,count=2,expectedCents=2000,notifyUnavailable=true,notes="Observação da ficha e complemento sintético"};
  await Send(staff1,HttpMethod.Post,fixedPath,linkedSeries with{employeeId=e1},404);
  staff1.DefaultRequestHeaders.Add("X-Orbe-Business","studio-qa");
  await Send(staff1,HttpMethod.Post,fixedPath,linkedSeries with{serviceId=serviceId},400);
  var linkedResult=await Send(staff1,HttpMethod.Post,fixedPath,linkedSeries);
  await Send(staff1,HttpMethod.Post,fixedPath,linkedSeries);
  await Send(staff1,HttpMethod.Post,fixedPath,linkedSeries with{serviceId=Id(inherited[0])},409);
  var studioAppointments=await Get(staff1,$"/api/v1/team/appointments?employeeId={secondEmployee}");
  var linkedOccurrences=studioAppointments.EnumerateArray().Where(x=>x.GetProperty("title").GetString()==linkedSeries.title).ToArray();
  var linkedClientBookings=await Get(client1,"/api/v1/bookings/mine?business=studio-qa");
  Check(linkedResult.GetProperty("pending").GetInt32()==1&&linkedOccurrences.Length==2&&
   linkedOccurrences.All(x=>x.GetProperty("clientCardId").GetString()==bookingCardId&&x.GetProperty("clientId").ValueKind==JsonValueKind.String&&
    x.GetProperty("serviceId").GetString()==Id(secondaryService)&&x.GetProperty("durationMinutes").GetInt32()==30&&x.GetProperty("expectedCents").GetInt64()==2000&&
    x.GetProperty("notes").GetString()==linkedSeries.notes)&&
   linkedClientBookings.EnumerateArray().Count(x=>x.GetProperty("title").GetString()==linkedSeries.title)==1,
   "Série mantém ficha, conta e serviço nas ocorrências confirmada e pendente sem duplicar");
  var linkedCardHistory=(await Get(staff1,$"/api/v1/team/clients/{bookingCardId}")).GetProperty("history");
  Check(linkedOccurrences.All(item=>linkedCardHistory.EnumerateArray().Any(row=>Id(row)==Id(item))),"Ficha vinculada exibe as ocorrências da série no histórico");
  var confirmedIndex=Array.FindIndex(linkedOccurrences,item=>item.GetProperty("status").GetString()=="Confirmed");
  var selectedOccurrence=linkedOccurrences[confirmedIndex];
  client1.DefaultRequestHeaders.Add("X-Orbe-Business","studio-qa");
  linkedOccurrences[confirmedIndex]=await Send(client1,HttpMethod.Post,$"/api/v1/bookings/{Id(selectedOccurrence)}/move",
   new{start="2026-12-07T14:00:00Z",version=selectedOccurrence.GetProperty("version").GetGuid()});
  client1.DefaultRequestHeaders.Remove("X-Orbe-Business");
  Check(!linkedOccurrences[confirmedIndex].TryGetProperty("notes",out _)&&
   (await Get(staff1,$"/api/v1/team/appointments/{Id(selectedOccurrence)}")).GetProperty("notes").GetString()==linkedSeries.notes,
   "A remarcação pela cliente não expõe nem altera as observações privadas do agendamento");
  var looseSeries=new{seriesId=Guid.NewGuid(),linkedSeries.employeeId,title="Série com dados avulsos",linkedSeries.kind,
   legacyClient="Nome de atendimento",manualClientPhone="11900007777",linkedSeries.firstDate,
   startTime="13:00:00",endTime="13:30:00",everyDays=7,count=2,expectedCents=2350};
  var cardsBeforeFixed=(await Get(staff1,$"/api/v1/team/clients?employeeId={secondEmployee}")).GetArrayLength();
  await Send(staff1,HttpMethod.Post,fixedPath,looseSeries with{legacyClient=""},400);
  await Send(staff1,HttpMethod.Post,fixedPath,looseSeries);
  await Send(staff1,HttpMethod.Post,fixedPath,looseSeries with{manualClientPhone="11900007778"},409);
  var looseOccurrences=(await Get(staff1,$"/api/v1/team/appointments?employeeId={secondEmployee}")).EnumerateArray()
   .Where(x=>x.GetProperty("title").GetString()==looseSeries.title).ToArray();
  Check(looseOccurrences.Length==2&&looseOccurrences.All(x=>x.GetProperty("clientId").ValueKind==JsonValueKind.Null&&
   x.GetProperty("clientCardId").ValueKind==JsonValueKind.Null&&x.GetProperty("serviceId").ValueKind==JsonValueKind.Null&&
   x.GetProperty("manualClientPhone").GetString()==looseSeries.manualClientPhone)&&
   (await Get(staff1,$"/api/v1/team/clients?employeeId={secondEmployee}")).GetArrayLength()==cardsBeforeFixed,
   "Série avulsa guarda o contato em cada ocorrência sem criar ficha nem vincular homônimos");
  foreach(var item in linkedOccurrences.Concat(looseOccurrences))
   await Send(staff1,HttpMethod.Delete,$"/api/v1/team/appointments/{Id(item)}",Version(item),204);
  staff1.DefaultRequestHeaders.Remove("X-Orbe-Business");
  await Send(client1,HttpMethod.Put,"/api/v1/owner/connection",new{version=Guid.NewGuid(),apiUrl="http://localhost"},403);Check(true,"Cliente não altera conexão central");
  await Send(client1,HttpMethod.Get,"/api/v1/team/entries",expected:403);await Send(client1,HttpMethod.Get,"/api/v1/owner/employees",expected:403);Check(true,"Cliente não acessa equipe ou financeiro");
  object Reservation(string employee,DateTimeOffset start)=>new{employeeId=employee,serviceId,start};
  await Send(client1,HttpMethod.Post,"/api/v1/bookings",Reservation(e1,At(9)),409,"closed-request");Check(true,"Reservas fechadas também são recusadas pela API");
  var settings=await Get(owner,"/api/v1/owner/settings");
  await Send(owner,HttpMethod.Put,"/api/v1/owner/settings",new{version=settings.GetProperty("version").GetString(),name="Orbe QA",importCompleted=true,publicBookingOpen=true,slotMinutes=15,leadMinutes=120,horizonDays=60,cancellationHours=24,timeZoneId="America/Sao_Paulo"});
  var slots=await Get(anonymous,$"/api/v1/public/availability?employeeId={e1}&serviceId={serviceId}&from=2026-11-02");
  Check(slots.GetProperty("days")[0].GetProperty("slots").GetArrayLength()==26,"Disponibilidade real respeita jornada dividida e duração");
  var rulesPath=$"/api/v1/team/booking-rules?employeeId={e1}";
  await Send(staff2,HttpMethod.Get,rulesPath,expected:403);
  var defaults=await Get(staff1,rulesPath);
  var custom=new{version=defaults.GetProperty("version").GetGuid(),enabled=true,appointmentGapMinutes=20,
   cancellationNoticeHours=(int?)12,rescheduleNoticeHours=(int?)24};
  var configured=await Send(staff1,HttpMethod.Put,rulesPath,custom);
  await Send(staff1,HttpMethod.Put,rulesPath,custom,409);
  var otherRules=await Get(staff2,$"/api/v1/team/booking-rules?employeeId={e2}");
  Check(otherRules.GetProperty("appointmentGapMinutes").GetInt32()==0&&otherRules.GetProperty("cancellationNoticeHours").ValueKind==JsonValueKind.Null,
   "Pausa e prazos ficam restritos ao profissional selecionado");
  var gapDay=At(10).AddDays(7);
  var gapAppointment=await Send(staff1,HttpMethod.Post,"/api/v1/team/appointments",new{employeeId=e1,title="Pausa QA",
   start=gapDay,end=gapDay.AddMinutes(30),expectedCents=0});
  var gapSlots=(await Get(anonymous,$"/api/v1/public/availability?employeeId={e1}&serviceId={serviceId}&from=2026-11-09"))
   .GetProperty("days")[0].GetProperty("slots").EnumerateArray().Select(x=>x.GetProperty("start").GetDateTimeOffset()).ToArray();
  Check(!gapSlots.Contains(gapDay.AddMinutes(-60))&&!gapSlots.Contains(gapDay.AddMinutes(45))&&gapSlots.Contains(gapDay.AddHours(1)),
   "Disponibilidade pública deixa a pausa dos dois lados de um atendimento");
  await Send(staff1,HttpMethod.Post,"/api/v1/team/appointments",new{employeeId=e1,title="Invade pausa",
   start=gapDay.AddMinutes(45),end=gapDay.AddHours(1),expectedCents=0},409);
  await Send(client1,HttpMethod.Post,"/api/v1/bookings",Reservation(e1,gapDay.AddMinutes(45)),409,"professional-gap-closed");
  var ruledBooking=await Send(client1,HttpMethod.Post,"/api/v1/bookings",Reservation(e1,gapDay.AddHours(1)),key:"professional-gap-open");
  var ruledMine=(await Get(client1,"/api/v1/bookings/mine")).EnumerateArray().Single(x=>Id(x)==Id(ruledBooking));
  Check(ruledMine.GetProperty("cancelUntil").GetDateTimeOffset()==gapDay.AddHours(-11)&&
   ruledMine.GetProperty("rescheduleUntil").GetDateTimeOffset()==gapDay.AddHours(-23)&&
   ruledMine.GetProperty("canCancel").GetBoolean()&&ruledMine.GetProperty("canReschedule").GetBoolean(),
   "Reserva mostra os prazos próprios de cancelamento e remarcação");
  factory.Clock.Now=At(0).AddDays(7);
  var outsideNotices=(await Get(client1,"/api/v1/bookings/mine")).EnumerateArray().Single(x=>Id(x)==Id(ruledBooking));
  Check(!outsideNotices.GetProperty("canCancel").GetBoolean()&&!outsideNotices.GetProperty("canReschedule").GetBoolean(),
   "Ações da cliente ficam indisponíveis depois dos prazos do profissional");
  await Send(client1,HttpMethod.Post,$"/api/v1/bookings/{Id(ruledBooking)}/cancel",Version(ruledBooking),409);
  await Send(client1,HttpMethod.Post,$"/api/v1/bookings/{Id(ruledBooking)}/move",new{start=gapDay.AddDays(7),version=ruledBooking.GetProperty("version")},409);
  await Send(client1,HttpMethod.Get,$"/api/v1/bookings/{Id(ruledBooking)}/availability?from=2026-11-16",expected:409);
  await Send(staff1,HttpMethod.Delete,$"/api/v1/team/appointments/{Id(ruledBooking)}",Version(ruledBooking),204);
  await Send(staff1,HttpMethod.Delete,$"/api/v1/team/appointments/{Id(gapAppointment)}",Version(gapAppointment),204);
  await Send(staff1,HttpMethod.Put,rulesPath,custom with{version=configured.GetProperty("version").GetGuid(),
   appointmentGapMinutes=0,cancellationNoticeHours=null,rescheduleNoticeHours=null});
  factory.Clock.Now=At(6);
  async Task<(HttpClient Client,int Code,JsonElement Row)> TryBook(HttpClient c,string key)
  {using var request=new HttpRequestMessage(HttpMethod.Post,"/api/v1/bookings"){Content=JsonContent.Create(Reservation(e1,At(9)))};request.Headers.Add("Idempotency-Key",key);using var response=await c.SendAsync(request);var row=await response.Content.ReadFromJsonAsync<JsonElement>();return(c,(int)response.StatusCode,row);}
  var race=await Task.WhenAll(TryBook(client1,"race-one"),TryBook(client2,"race-two"));
  Check(race.Count(x=>x.Code==200)==1&&race.Count(x=>x.Code==409)==1,"Duas clientes simultâneas: exatamente uma reserva confirmada");
  var winner=race.Single(x=>x.Code==200);var booking=winner.Row;var loser=race.Single(x=>x.Code==409).Client;
  var key=winner.Client==client1?"race-one":"race-two";
  var replay=await Send(winner.Client,HttpMethod.Post,"/api/v1/bookings",Reservation(e1,At(9)),key:key);Check(Id(replay)==Id(booking),"Idempotência retorna a mesma reserva");
  await Send(winner.Client,HttpMethod.Post,"/api/v1/bookings",Reservation(e1,At(10)),409,key);Check(true,"Chave de confirmação não pode ser reutilizada com outro horário");
  await Send(loser,HttpMethod.Post,$"/api/v1/bookings/{Id(booking)}/cancel",Version(booking),404);Check(true,"Cliente não cancela reserva de outra pessoa");
  var money=await Send(staff1,HttpMethod.Post,"/api/v1/team/entries",new{employeeId=e1,appointmentId=Id(booking),description="Recebimento vinculado",kind="Receita",date="2026-11-02",cents=10000});
  var loose=await Send(staff1,HttpMethod.Post,"/api/v1/team/entries",new{employeeId=e1,description="Avulso",kind="Despesa",date="2026-11-02",cents=1000});
  var otherMoney=await Get(staff2,"/api/v1/team/entries");Check(otherMoney.GetArrayLength()==0,"Financeiro individual não revela lançamentos de outro funcionário");
  await Send(staff2,HttpMethod.Delete,$"/api/v1/team/entries/{Id(money)}",Version(money),403);Check(true,"Funcionário não exclui financeiro de outro");
  await Send(staff1,HttpMethod.Post,"/api/v1/team/blocks",new{employeeId=e1,title="Compromisso privado",kind="Compromisso",start=At(9,30),end=At(10,30)},409);Check(true,"Compromisso que conflita com reserva é recusado");
  await Send(staff1,HttpMethod.Put,$"/api/v1/team/hours?employeeId={e1}",new{version=ownHours.GetProperty("version").GetString(),weekly=Array.Empty<object>(),exceptions=Array.Empty<object>()},409);Check(true,"Mudança de jornada que perde reserva é recusada");
  var bookingPath=$"/api/v1/team/appointments/{Id(booking)}";
  await Send(staff2,HttpMethod.Get,bookingPath+"/deletion-preview",expected:403);
  var deletionPreview=await Get(staff1,bookingPath+"/deletion-preview");
  Check(deletionPreview.GetProperty("entryCount").GetInt32()==1&&deletionPreview.GetProperty("entries").EnumerateArray().Single().GetProperty("description").GetString()=="Recebimento vinculado",
   "Prévia de exclusão mostra apenas os lançamentos vinculados ao agendamento");
  object ConfirmDeletion(JsonElement preview)=>new{version=preview.GetProperty("version"),impactVersion=preview.GetProperty("impactVersion")};
  await Send(staff1,HttpMethod.Put,$"/api/v1/team/entries/{Id(money)}",new{version=money.GetProperty("version"),description="Recebimento revisado",date="2026-11-02",cents=12000});
  await Send(staff1,HttpMethod.Delete,bookingPath,ConfirmDeletion(deletionPreview),409);
  await Send(staff1,HttpMethod.Delete,bookingPath,ConfirmDeletion(await Get(staff1,bookingPath+"/deletion-preview")),204);
  Check((await Get(staff1,"/api/v1/team/entries")).EnumerateArray().Single().GetProperty("id").GetString()==Id(loose),"Exclusão transacional remove financeiro vinculado e mantém avulso");
  var deletionAudit=await Get(owner,"/api/v1/platform/records/audit?businessId=1&q="+Id(booking));
  Check(deletionAudit.EnumerateArray().Any(x=>x.GetProperty("name").GetString()=="Agendamento excluído"),"A exclusão confirmada aparece no histórico de alterações da empresa");
  var later=await Send(client1,HttpMethod.Post,"/api/v1/bookings",Reservation(e1,At(10).AddDays(7)),key:"later-one");
  await Send(client2,HttpMethod.Post,"/api/v1/bookings",Reservation(e1,At(11).AddDays(7)),key:"later-two");
  await Send(client1,HttpMethod.Post,$"/api/v1/bookings/{Id(later)}/move",new{version=later.GetProperty("version").GetString(),start=At(11).AddDays(7)},409);
  var retained=(await Get(client1,"/api/v1/bookings/mine")).EnumerateArray().Single(x=>Id(x)==Id(later));Check(retained.GetProperty("start").GetDateTimeOffset()==At(10).AddDays(7),"Remarcação que falha preserva horário antigo");
  var beforeCancel=await Send(staff1,HttpMethod.Post,"/api/v1/team/entries",new{employeeId=e1,appointmentId=Id(later),description="Já recebido",kind="Receita",date="2026-11-02",cents=10000});
  factory.Clock.Now=later.GetProperty("clientReservedAt").GetDateTimeOffset().AddHours(24).AddSeconds(1);await Send(client1,HttpMethod.Post,$"/api/v1/bookings/{Id(later)}/cancel",Version(later),409);Check(true,"Cancelamento recusa prazo menor que 24 horas");
  factory.Clock.Now=later.GetProperty("clientReservedAt").GetDateTimeOffset().AddHours(24);await Send(client1,HttpMethod.Post,$"/api/v1/bookings/{Id(later)}/cancel",Version(later),204);
  Check((await Get(staff1,"/api/v1/notifications")).GetProperty("items").EnumerateArray().Any(x=>x.GetProperty("kind").GetString()=="Cancellation"&&x.GetProperty("appointmentId").GetString()==Id(later)),"Profissional recebe aviso do cancelamento da cliente");
  Check((await Get(staff1,"/api/v1/team/entries")).EnumerateArray().Any(x=>Id(x)==Id(beforeCancel)),"Cancelamento no limite exato libera reserva e preserva valores registrados");
  factory.Clock.Now=At(6);
  await Send(staff2,HttpMethod.Post,"/api/v1/team/blocks",new{employeeId=e2,title="Folga privada",kind="Folga",start=At(0),end=At(0).AddDays(1),notes="private-reason"});
  var hidden=await Get(anonymous,$"/api/v1/public/availability?employeeId={e2}&serviceId={serviceId}&from=2026-11-02");Check(hidden.GetProperty("days")[0].GetProperty("slots").GetArrayLength()==0&&!hidden.ToString().Contains("private-reason"),"Folga integral remove vagas sem expor motivo privado");
  using(var scope=factory.Services.CreateScope())
  {
   var db=scope.ServiceProvider.GetRequiredService<OrbeDb>();db.Appointments.Add(new(){EmployeeId=e1,Title="Colisão direta de teste",Start=At(11).AddDays(7).ToUniversalTime(),End=At(12).AddDays(7).ToUniversalTime()});
   try{await db.SaveChangesAsync();throw new Exception("Banco aceitou sobreposição");}catch(DbUpdateException e)when(e.InnerException is PostgresException{SqlState:"23P01"}){Check(true,"PostgreSQL impede sobreposição mesmo fora da API");}
  }
  var browser=factory.CreateClient();var csrf=await Get(browser,"/api/v1/auth/csrf");browser.DefaultRequestHeaders.Add("X-CSRF-TOKEN",csrf.GetProperty("token").GetString());await Send(browser,HttpMethod.Post,"/api/v1/auth/login",new{login="staff1",password=Password});browser.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");await Send(browser,HttpMethod.Put,"/api/v1/auth/me",new{fullName="Forjado",phone="11999990000"},400);Check(true,"Sessão do navegador exige proteção CSRF para alterar dados");
  var inactiveAppointment=await Send(owner,HttpMethod.Post,"/api/v1/team/appointments",new{employeeId=e2,title="Histórico de profissional inativo",start=At(14).AddDays(21),end=At(15).AddDays(21),expectedCents=0});
  var employees=await Get(owner,"/api/v1/owner/employees");var latest=employees.EnumerateArray().Single(x=>Id(x)==e2);await SetEmployee(e2,latest,false);await Send(staff2,HttpMethod.Get,"/api/v1/team/appointments",expected:403);Check(true,"Desativar vínculo bloqueia agenda sem revogar a conta pessoal");
  await SetHours(owner,e2,week);Check(true,"Owner ajusta jornada de profissional inativo sem reabrir seu acesso");
  await Send(owner,HttpMethod.Put,"/api/v1/team/appointments/"+Id(inactiveAppointment),new{employeeId=e2,title="Histórico ajustado",start=At(14).AddDays(21),end=At(15).AddDays(21),expectedCents=0,version=inactiveAppointment.GetProperty("version").GetString()});Check(true,"Owner pode editar atendimento existente de profissional desativado");
  await Send(owner,HttpMethod.Post,"/api/v1/team/entries",new{employeeId=e2,appointmentId=Id(inactiveAppointment),description="Recebimento após desativação",kind="Receita",date="2026-11-02",cents=500});Check(true,"Owner registra financeiro histórico sem reativar conta desativada");
  await Send(owner,HttpMethod.Post,"/api/v1/team/appointments",new{employeeId=e2,title="Novo não permitido",start=At(16).AddDays(21),end=At(17).AddDays(21),expectedCents=0},400);Check(true,"Novos atendimentos continuam bloqueados para profissional inativo");
  await Send(staff1,HttpMethod.Get,"/api/v1/team/hours?employeeId="+e2,expected:403);Check(true,"Permissão de manutenção do inativo não libera agenda de outro funcionário");
  await Send(client1,HttpMethod.Post,"/api/v1/auth/password",new{currentPassword=Password,newPassword="AnotherSyntheticPassword123"});await Send(client1,HttpMethod.Get,"/api/v1/auth/me",expected:401);Check(true,"Troca de senha revoga sessão anterior");
  await Send(anonymous,HttpMethod.Post,"/api/v1/auth/recover",new{email="cliente2@example.test"});
  var recovery=factory.Mail.Items.Last(x=>x.To=="cliente2@example.test"&&x.Subject.Contains("Recuperar"));var recoveryUrl=new Uri(recovery.Body[recovery.Body.IndexOf("http",StringComparison.Ordinal)..]);var recoveryQuery=Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(recoveryUrl.Query);
  var existingUserId=recoveryQuery["userId"].ToString();
  var missingUserId=Guid.NewGuid().ToString();
  var existingReset=await Send(anonymous,HttpMethod.Post,"/api/v1/auth/reset",new{userId=existingUserId,token="invalid",password=Password},400);
  var missingReset=await Send(anonymous,HttpMethod.Post,"/api/v1/auth/reset",new{userId=missingUserId,token="invalid",password=Password},400);
  Check(existingReset.GetRawText()==missingReset.GetRawText(),"Redefinição com token inválido não revela se o identificador existe");
  var existingConfirm=await Send(anonymous,HttpMethod.Post,$"/api/v1/auth/confirm?userId={Uri.EscapeDataString(existingUserId)}&token=invalid",expected:400);
  var missingConfirm=await Send(anonymous,HttpMethod.Post,$"/api/v1/auth/confirm?userId={missingUserId}&token=invalid",expected:400);
  Check(existingConfirm.GetRawText()==missingConfirm.GetRawText(),"Confirmação com token inválido não revela se o identificador existe");
  await Send(anonymous,HttpMethod.Post,"/api/v1/auth/reset",new{userId=recoveryQuery["userId"].ToString(),token=recoveryQuery["token"].ToString(),password="RecoveredSyntheticPassword123"});await Send(client2,HttpMethod.Get,"/api/v1/auth/me",expected:401);Check(true,"Recuperação por e-mail revoga sessões anteriores");
  var closedSettings=await Get(owner,"/api/v1/owner/settings");
  object Policy(JsonElement s,bool open)=>new{version=s.GetProperty("version").GetString(),name="Orbe QA",importCompleted=true,publicBookingOpen=open,slotMinutes=15,leadMinutes=120,horizonDays=60,cancellationHours=24,timeZoneId="America/Sao_Paulo"};
  await Send(owner,HttpMethod.Put,"/api/v1/owner/settings",Policy(closedSettings,false));
  var bundle=new{appointments=new[]{new{id="legacy-a",title="Histórico importado",kind="Atendimento",start="2026-10-01T09:00:00",end="2026-10-01T10:00:00",client="Nome legado",notes="Nota preservada",expectedCents=9000}},entries=new object[]{new{id="legacy-linked",description="Recebido legado",kind="Receita",date="2026-10-01",cents=9000,appointmentId="legacy-a"},new{id="legacy-loose",description="Avulso legado",kind="Despesa",date="2026-10-01",cents=1000,appointmentId=(string?)null},new{id="legacy-orphan",description="Vínculo antigo removido",kind="Receita",date="2026-10-01",cents=2000,appointmentId="old-deleted"}}};
  var preview=await Send(owner,HttpMethod.Post,"/api/v1/owner/import/preview",bundle);Check(preview.GetProperty("income").GetInt64()==11000&&preview.GetProperty("expense").GetInt64()==1000&&preview.GetProperty("orphanLinks").GetInt32()==1,"Prévia de importação confere valores e vínculo órfão");
  await Send(owner,HttpMethod.Post,"/api/v1/owner/import/commit",bundle);var again=await Send(owner,HttpMethod.Post,"/api/v1/owner/import/commit",bundle);Check(again.GetProperty("alreadyImported").GetBoolean(),"Importação idempotente não duplica registros");
  var pending=await Get(owner,"/api/v1/owner/import/unassigned");var legacy=pending.GetProperty("appointments").EnumerateArray().Single(x=>Id(x)=="legacy-a");Check(legacy.GetProperty("legacyClient").GetString()=="Nome legado"&&legacy.GetProperty("notes").GetString()=="Nota preservada"&&legacy.GetProperty("start").GetDateTimeOffset().Hour==12,"Importação preserva IDs, texto e horário convertido pelo fuso");
  Check(!(await Get(staff1,"/api/v1/team/appointments")).EnumerateArray().Any(x=>Id(x)=="legacy-a"),"Registros não atribuídos ficam invisíveis ao funcionário");
  await Send(owner,HttpMethod.Put,"/api/v1/owner/settings",Policy(await Get(owner,"/api/v1/owner/settings"),true),409);Check(true,"Reservas não abrem antes da atribuição dos eventos antigos");
  await Send(owner,HttpMethod.Post,"/api/v1/owner/import/appointments/legacy-a/assign",new{employeeId=e1,version=legacy.GetProperty("version").GetString()},204);
  var assigned=(await Get(staff1,"/api/v1/team/entries")).EnumerateArray().Single(x=>Id(x)=="legacy-linked");Check(assigned.GetProperty("employeeId").GetString()==e1,"Atribuir evento também atribui seu financeiro vinculado");
  using(var scope=factory.Services.CreateScope())
  {
   var db=scope.ServiceProvider.GetRequiredService<OrbeDb>();var orphan=await db.Entries.SingleAsync(x=>x.Id=="legacy-orphan");Check(orphan.AppointmentId is null&&orphan.LegacyAppointmentId=="old-deleted"&&!await db.Users.AnyAsync(x=>x.FullName=="Nome legado"),"Vínculo órfão preservado sem inventar evento ou conta de cliente");
  }
  var rollback=await Send(owner,HttpMethod.Post,"/api/v1/team/appointments",new{employeeId=e1,title="AtomicRollbackTest",start=At(15).AddDays(14),end=At(16).AddDays(14),expectedCents=1000});var rollbackMoney=await Send(owner,HttpMethod.Post,"/api/v1/team/entries",new{employeeId=e1,appointmentId=Id(rollback),description="Valor que precisa permanecer",kind="Receita",date="2026-11-02",cents=1000});
  using(var scope=factory.Services.CreateScope())
  {
   var db=scope.ServiceProvider.GetRequiredService<OrbeDb>();await db.Database.ExecuteSqlRawAsync("CREATE FUNCTION orbe_test_delete_failure() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN IF OLD.\"Title\"='AtomicRollbackTest' THEN RAISE EXCEPTION 'synthetic failure'; END IF; RETURN OLD; END $$; CREATE TRIGGER orbe_test_delete_failure BEFORE DELETE ON \"Appointments\" FOR EACH ROW EXECUTE FUNCTION orbe_test_delete_failure()");
  }
  await Send(owner,HttpMethod.Delete,$"/api/v1/team/appointments/{Id(rollback)}",Version(rollback),500);
  using(var scope=factory.Services.CreateScope())
  {
   var db=scope.ServiceProvider.GetRequiredService<OrbeDb>();Check(await db.Appointments.AnyAsync(x=>x.Id==Id(rollback))&&await db.Entries.AnyAsync(x=>x.Id==Id(rollbackMoney)),"Erro de exclusão reverte evento e financeiro na mesma transação");await db.Database.ExecuteSqlRawAsync("DROP TRIGGER orbe_test_delete_failure ON \"Appointments\"; DROP FUNCTION orbe_test_delete_failure()");
  }
  using(var native=new Agenda.Core.CloudApi("http://localhost",factory.Server.CreateHandler()))
  {
   var session=await native.Login("staff1",Password);native.AccessToken=session.AccessToken;await native.ConfigureZone();var repo=new Agenda.Core.CloudAgendaRepository(native,e1);
   Check(session.Profile.Team&&!session.Profile.Owner&&(await repo.Appointments()).Any(x=>x.Value.Id=="legacy-a"),"Cliente compartilhado MAUI autentica e lê agenda convertida para o fuso do negócio");
   var item=new Agenda.Core.Appointment(Guid.NewGuid().ToString("N"),"Atendimento pelo cliente nativo",Agenda.Core.EventKind.Atendimento,new(2026,11,23,14,0,0),new(2026,11,23,15,0,0),"Cliente sem conta",null,2000);
   await repo.Save(item);var stored=(await repo.Appointments()).Single(x=>x.Value.Title==item.Title);await repo.Save(item with{Id=stored.Value.Id,Title="Nativo atualizado"},stored.Snapshot);
   stored=(await repo.Appointments()).Single(x=>x.Value.Id==stored.Value.Id);Check(stored.Value.Title=="Nativo atualizado"&&stored.Value.Start==item.Start,"Cliente MAUI cria/edita evento com snapshot e horário local sem deslocamento");
   var nativeMoney=new Agenda.Core.MoneyEntry(Guid.NewGuid().ToString("N"),"Vinculado pelo app",Agenda.Core.EntryKind.Receita,new(2026,11,23),2000,stored.Value.Id);await Task.WhenAll(repo.Save(nativeMoney),repo.Save(nativeMoney));await repo.Save(nativeMoney);Check((await repo.Entries()).Count(x=>x.Value.Id==nativeMoney.Id)==1,"Confirmações financeiras simultâneas e repetidas pelo app não duplicam lançamento");await repo.Delete(stored);Check((await repo.Entries()).All(x=>x.Value.AppointmentId!=stored.Value.Id),"Cliente MAUI usa exclusão financeira transacional da nuvem");
   var block=new Agenda.Core.Appointment(Guid.NewGuid().ToString("N"),"Folga via app",Agenda.Core.EventKind.Folga,new(2026,11,30,0,0,0),new(2026,12,1,0,0,0),null,null,0);await Task.WhenAll(repo.Save(block),repo.Save(block));Check((await repo.Appointments()).Count(x=>x.Value.Id==block.Id)==1,"Repetir bloqueio simultaneamente no app não duplica evento");var blocked=(await repo.Appointments()).Single(x=>x.Value.Title==block.Title);await repo.Save(block with{Id=blocked.Value.Id,Title="Folga ajustada"},blocked.Snapshot);blocked=(await repo.Appointments()).Single(x=>x.Value.Id==blocked.Value.Id);Check(blocked.Value.Title=="Folga ajustada","Cliente MAUI cria e edita bloqueio integral com controle de versão");await repo.Delete(blocked);
  }
  using(var limited=new OrbeFactory(connection,2)){var c=limited.CreateClient();await Send(c,HttpMethod.Post,"/api/v1/auth/recover",new{email="absent@example.test"});await Send(c,HttpMethod.Post,"/api/v1/auth/recover",new{email="absent@example.test"});await Send(c,HttpMethod.Post,"/api/v1/auth/recover",new{email="absent@example.test"},429);Check(true,"Limite de tentativas é aplicado pelo servidor");}
  factory.Mail.Ready=false;
  var opening=JsonSerializer.Deserialize<Dictionary<string,JsonElement>>((await Get(owner,"/api/v1/owner/settings")).GetRawText())!;opening["publicBookingOpen"]=JsonSerializer.SerializeToElement(true);
  await Send(owner,HttpMethod.Put,"/api/v1/owner/settings",opening,409);Check(true,"Servidor recusa abrir reservas públicas enquanto SMTP está adiado");
  var knownRecovery=await Send(anonymous,HttpMethod.Post,"/api/v1/auth/recover",new{email="owner@example.test"},503);
  var absentRecovery=await Send(anonymous,HttpMethod.Post,"/api/v1/auth/recover",new{email="unregistered@example.test"},503);
  Check(knownRecovery.GetProperty("message").GetString()==absentRecovery.GetProperty("message").GetString(),"Sem SMTP a recuperação fica fechada sem revelar se a conta existe");
  await Send(anonymous,HttpMethod.Post,"/api/v1/auth/register",new{fullName="Cadastro Fechado",email="closed@example.test",phone="11999999999",birthDate="2000-01-01",password=Password},503);Check(true,"Cadastro de cliente é recusado enquanto envio de e-mail não está pronto");
  var config=factory.Services.GetRequiredService<IConfiguration>();config["Preview:AllowUnverifiedClients"]="true";
  Check((await Get(anonymous,"/api/v1/public/info")).GetProperty("testMode").GetBoolean(),"Modo de testes sem e-mail é explicitamente identificado no site");
  var previewRegistration=await Send(anonymous,HttpMethod.Post,"/api/v1/auth/register",new{fullName="Cliente Teste",email="preview@example.test",phone="11999999999",birthDate="2000-01-01",password=Password},202);
  Check(!previewRegistration.GetProperty("emailConfirmationRequired").GetBoolean(),"Cadastro de testes funciona sem envio de e-mail");
  foreach(var address in new[]{"preview@example.test","security-missing@example.test"})
  {
   await Send(anonymous,HttpMethod.Post,"/api/v1/auth/register",new{fullName="Cliente Teste",email=address,phone="11999999999",birthDate="2000-01-01",password="short"},400);
   await Send(anonymous,HttpMethod.Post,"/api/v1/auth/resend",new{email=address},401);
  }
  Check(true,"Cadastro inválido e reenvio indisponível não revelam se o e-mail existe");
  var previewClient=await Login("preview@example.test");var previewMe=await Get(previewClient,"/api/v1/auth/me");
  Check(!previewMe.GetProperty("emailConfirmed").GetBoolean()&&previewMe.GetProperty("roles").EnumerateArray().Single().GetString()=="Client","Teste não marca e-mail como verificado nem promove o cliente");
  await Send(previewClient,HttpMethod.Get,"/api/v1/owner/employees",expected:403);
  config["Preview:AllowUnverifiedClients"]="false";
  await Send(anonymous,HttpMethod.Post,"/api/v1/auth/token",new{login="preview@example.test",password=Password},403);
  await Send(previewClient,HttpMethod.Get,"/api/v1/auth/me",expected:401);Check(true,"Desativar testes fecha login e sessões de clientes ainda não verificados");
  await ProfessionalServiceChecks.Verify(owner,anonymous,factory);
  await NotificationChecks.Verify(owner,anonymous,factory);
  await BusinessFeatureChecks.Verify(owner,anonymous,factory);
  await AvailabilityFeatureChecks.Verify(owner,anonymous,factory);
  await ReceiptBirthdayChecks.Verify(owner,anonymous,factory);
  var initialClock=factory.Clock.Now;
  factory.Mail.Ready=true;
  using var trialBuyer=await Client("trialcase");
  await Send(anonymous,HttpMethod.Post,"/api/v1/trials",new{plan="professional"},401);
  var personalTrial=await Send(trialBuyer,HttpMethod.Post,"/api/v1/trials",new{plan="professional"});
  var repeated=await Send(trialBuyer,HttpMethod.Post,"/api/v1/trials",new{plan="professional"});
  Check(personalTrial.GetProperty("slug").GetString()==repeated.GetProperty("slug").GetString()&&personalTrial.GetProperty("trialUntil").GetDateTimeOffset()==initialClock.AddDays(30),"Teste profissional dura 30 dias e reenvio não cria novo espaço");
  using var trialUser=await Login("trialcase@example.test");
  trialUser.DefaultRequestHeaders.Add("X-Orbe-Business",personalTrial.GetProperty("slug").GetString());
  Check(!(await Get(trialUser,"/api/v1/public/info")).GetProperty("companyClientsAvailable").GetBoolean(),"A agenda individual oferece apenas as fichas do profissional");
  await Send(trialUser,HttpMethod.Get,clientDirectoryPath+"?offset=0&includeCards=true",expected:403);
  var access=await Get(trialUser,"/api/v1/team/access");
  Check(access.GetProperty("agendaLimit").GetInt32()==1&&!access.GetProperty("expired").GetBoolean(),"O teste profissional libera uma agenda ativa");
  await Send(trialUser,HttpMethod.Post,"/api/v1/owner/employees",new{userName="extra.qa",email="extra.qa@example.test",fullName="Agenda 2",password=Password},409);
  var trialEmployee=Id((await Get(trialUser,"/api/v1/team/employees")).EnumerateArray().Single());
  var expires=initialClock.AddDays(30);
  var appointmentDate=DateOnly.FromDateTime(expires.AddDays(1).DateTime);
  var upcomingStart=new DateTimeOffset(appointmentDate.ToDateTime(new TimeOnly(10,0)),expires.Offset);
  await SetHours(trialUser,trialEmployee,[new{day=(int)appointmentDate.DayOfWeek,window=new{startMinute=540,endMinute=720}}]);
  var upcoming=await Send(trialUser,HttpMethod.Post,"/api/v1/team/appointments",new{employeeId=trialEmployee,title="Reserva existente QA",start=upcomingStart,end=upcomingStart.AddMinutes(30),expectedCents=5000});
  var priorService=await Send(trialUser,HttpMethod.Post,"/api/v1/team/appointments",new{employeeId=trialEmployee,title="Atendimento concluído QA",start=expires.AddDays(-1),end=expires.AddDays(-1).AddMinutes(30),expectedCents=5000,priceFrom=true});
  factory.Clock.Now=initialClock.AddDays(30);
  using var expiredTrialUser=await Login("trialcase@example.test");
  expiredTrialUser.DefaultRequestHeaders.Add("X-Orbe-Business",personalTrial.GetProperty("slug").GetString());
  Check((await Get(expiredTrialUser,"/api/v1/team/access")).GetProperty("expired").GetBoolean(),"Teste vence no instante previsto");
  await Get(expiredTrialUser,"/api/v1/team/appointments");
  await Send(expiredTrialUser,HttpMethod.Post,"/api/v1/team/appointments",new{title="Bloqueado após fim"},403);
  var moveExisting=$"/api/v1/team/appointments/{Id(upcoming)}/reschedule";
  await Send(expiredTrialUser,HttpMethod.Post,moveExisting,new{start=upcomingStart.AddHours(3),version=upcoming.GetProperty("version")},409);
  var afterExpiryMove=await Send(expiredTrialUser,HttpMethod.Post,moveExisting,new{start=upcomingStart.AddHours(1),version=upcoming.GetProperty("version")});
  Check(afterExpiryMove.GetProperty("end").GetDateTimeOffset()==upcomingStart.AddMinutes(90),"Após vencer o teste, administrador pode remarcar atendimento existente respeitando jornada e duração");
  var receiptDate=DateOnly.FromDateTime(expires.AddDays(-1).DateTime);
  object TrialReceipt(string? appointmentId)=>new{employeeId=trialEmployee,appointmentId,description="Recebimento QA",kind="Receita",date=receiptDate,cents=5000};
  await Send(expiredTrialUser,HttpMethod.Post,"/api/v1/team/entries",TrialReceipt(null),403);
  await Send(expiredTrialUser,HttpMethod.Post,"/api/v1/team/entries",TrialReceipt(Id(upcoming)),403);
  var postExpiryReceipt=await Send(expiredTrialUser,HttpMethod.Post,"/api/v1/team/entries",TrialReceipt(Id(priorService)));
  var editedReceipt=await Send(expiredTrialUser,HttpMethod.Put,$"/api/v1/team/entries/{Id(postExpiryReceipt)}",new{version=postExpiryReceipt.GetProperty("version"),description="Recebimento corrigido QA",date=receiptDate,cents=6000});
  Check(editedReceipt.GetProperty("cents").GetInt64()==6000,"Após vencer o teste, profissional registra e corrige recebimento de atendimento já concluído");
  await Send(expiredTrialUser,HttpMethod.Post,$"/api/v1/bookings/{Id(upcoming)}/cancel",Version(afterExpiryMove),204);
  factory.Clock.Now=initialClock;
  var businessTrial=await Send(trialBuyer,HttpMethod.Post,"/api/v1/trials",new{plan="business",companyName="Studio Trial"});
  trialUser.DefaultRequestHeaders.Remove("X-Orbe-Business");
  trialUser.DefaultRequestHeaders.Add("X-Orbe-Business",businessTrial.GetProperty("slug").GetString());
  Check((await Get(trialUser,"/api/v1/public/info")).GetProperty("companyClientsAvailable").GetBoolean(),"A área de empresa oferece o diretório mesmo com uma única agenda");
  var businessAccess=await Get(trialUser,"/api/v1/team/access");
  var companyProfile=await Get(trialUser,"/api/v1/auth/me");
  Check(businessAccess.GetProperty("agendaLimit").GetInt32()==5&&(await Get(trialUser,"/api/v1/team/employees")).EnumerateArray().All(x=>!x.GetProperty("enabled").GetBoolean())&&
   companyProfile.GetProperty("roles").EnumerateArray().Any(x=>x.GetString()==Roles.Owner)&&companyProfile.GetProperty("employeeId").ValueKind==JsonValueKind.Null,
   "Administrador do teste Empresas gerencia a equipe sem consumir vaga até ativar sua agenda");
  object StaffSeat(int index)=>new{userName=$"seat{index}.qa",email=$"seat{index}.qa@example.test",fullName=$"Agenda sintética {index}",password=Password};
  var seats=new List<JsonElement>();
  for(var i=1;i<=5;i++)seats.Add(await Send(trialUser,HttpMethod.Post,"/api/v1/owner/employees",StaffSeat(i)));
  await Send(trialUser,HttpMethod.Post,"/api/v1/owner/employees",StaffSeat(6),409);
  await Send(trialUser,HttpMethod.Delete,$"/api/v1/owner/memberships/{Id(seats[0])}",Version(seats[0]),204);
  await Send(trialUser,HttpMethod.Post,"/api/v1/owner/employees",StaffSeat(6));
  Check((await Get(trialUser,"/api/v1/team/employees")).EnumerateArray().Count(x=>x.GetProperty("enabled").GetBoolean())==5,"Teste Empresas bloqueia a sexta agenda e permite reutilizar a vaga liberada");
  const string grants="/api/v1/platform/complimentary-access";
  await Send(trialUser,HttpMethod.Get,grants,expected:403);
  var grant=await Send(owner,HttpMethod.Post,grants,new{username="trialcase@example.test"});
  await Send(owner,HttpMethod.Post,grants,new{username="trialcase@example.test"},409);
  using var granted=await Login("trialcase@example.test");
  granted.DefaultRequestHeaders.Add("X-Orbe-Business",grant.GetProperty("slug").GetString());
  var grantedAccess=await Get(granted,"/api/v1/team/access");
  Check(grantedAccess.GetProperty("complimentaryActive").GetBoolean()&&grantedAccess.GetProperty("trialUntil").ValueKind==JsonValueKind.Null,"Concessão gratuita independente, sem prazo ou permissão global");
  var grantPath=grants+"/"+grant.GetProperty("id").GetInt32();
  var revoked=await Send(owner,HttpMethod.Put,grantPath,new{version=grant.GetProperty("version"),active=false});
  await Send(granted,HttpMethod.Post,"/api/v1/team/appointments",new{title="Concessão revogada"},403);
  await Send(owner,HttpMethod.Put,grantPath,new{version=revoked.GetProperty("version"),active=true});
  Check((await Get(granted,"/api/v1/team/access")).GetProperty("complimentaryActive").GetBoolean(),"Revoga e reativa concessão preservando o espaço");
  using var linkingStaff=await Login("staff1");
  linkingStaff.DefaultRequestHeaders.Add("X-Orbe-Business","studio-qa");
  var manualForLink=await Send(linkingStaff,HttpMethod.Post,"/api/v1/team/clients",new{employeeId=secondEmployee,name="Cliente para vínculo"});
  var bookingForLink=await Send(linkingStaff,HttpMethod.Post,"/api/v1/team/appointments",new{employeeId=secondEmployee,clientCardId=Id(manualForLink),title="Histórico QA",start=At(17),end=At(17,30),expectedCents=0});
  await Send(linkingStaff,HttpMethod.Post,$"/api/v1/team/clients/{Id(manualForLink)}/link",new{email="trialcase@example.test"},204);
  var invite=factory.Mail.Items.Last(x=>x.Subject=="Vincule sua ficha no Orbe");
  var link=new Uri(invite.Body.Split(' ').Last());
  var query=Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(link.Query);
  var confirmation=$"/api/v1/client-card-link/{query["empresa"]}/{query["ficha"]}";
  var token=new{token=query["token"].ToString()};
  using var otherClient=await Client("othercardlink");
  await Send(otherClient,HttpMethod.Post,confirmation,token,400);
  await Send(trialBuyer,HttpMethod.Post,confirmation,token,204);
  await Send(trialBuyer,HttpMethod.Post,confirmation,token,400);
  var linked=await Get(linkingStaff,$"/api/v1/team/clients/{Id(manualForLink)}");
  Check(linked.GetProperty("card").GetProperty("clientId").ValueKind==JsonValueKind.String&&linked.GetProperty("history").EnumerateArray().Any(x=>Id(x)==Id(bookingForLink)),"Somente a conta convidada vincula a ficha uma vez e mantém o histórico");
  await Send(owner,HttpMethod.Post,grants+"/invite",new{fullName="Profissional Convidada",email="freeinvite@example.test"},204);
  var freeInvite=new Uri(factory.Mail.Items.Last(x=>x.Subject=="Ative seu acesso profissional gratuito ao Orbe").Body.Split(' ').Last());
  var freeQuery=Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(freeInvite.Query);
  var activate=new{userId=freeQuery["userId"].ToString(),token=freeQuery["token"].ToString(),password=Password};
  await Send(anonymous,HttpMethod.Post,"/api/v1/complimentary-access/activate",activate,204);
  await Send(anonymous,HttpMethod.Post,"/api/v1/complimentary-access/activate",activate,400);
  using var freeUser=await Login("freeinvite@example.test");
  Check((await Get(freeUser,"/api/v1/businesses/mine")).GetArrayLength()==1,"Convite cria conta e ativa espaço grátis uma única vez");
  const string records="/api/v1/platform/records/employees?businessId=1&q=Profissional";
  await Send(freeUser,HttpMethod.Get,records,expected:403);
  Check((await Get(owner,records)).GetArrayLength()>0,"Consulta administrativa aplica busca e bloqueia usuários comuns");
  using var scopedOwner=await Login("WillianBN");
  scopedOwner.DefaultRequestHeaders.Add("X-Orbe-Business","studio-qa");
  Check((await Get(scopedOwner,"/api/v1/auth/me")).GetProperty("roles").EnumerateArray().Any(x=>x.GetString()==Roles.Owner),
   "Administração global mantém o perfil administrativo ao abrir outra empresa");
  var destination=await Send(scopedOwner,HttpMethod.Post,"/api/v1/owner/memberships",new{username="freeinvite@example.test",administrator=true});
  var appointment=await Get(scopedOwner,$"/api/v1/team/appointments/{Id(bookingForLink)}");
  var transferPath=$"/api/v1/team/appointments/{Id(bookingForLink)}/transfer";
  var transfer=new{version=appointment.GetProperty("version"),employeeId=Id(destination)};
  trialBuyer.DefaultRequestHeaders.Add("X-Orbe-Business","studio-qa");
  await Send(trialBuyer,HttpMethod.Post,transferPath,transfer,403);
  await Send(scopedOwner,HttpMethod.Post,transferPath,transfer,409);
  await SetHours(scopedOwner,Id(destination),[new{day=1,window=new{startMinute=1020,endMinute=1080}}]);
  var transferred=await Send(scopedOwner,HttpMethod.Post,transferPath,transfer);
  Check(transferred.GetProperty("employeeId").GetString()==Id(destination)&&transferred.GetProperty("clientCardId").GetString()!=Id(manualForLink),"Transferência respeita jornada e usa a ficha da agenda de destino");
  Check((await Get(trialBuyer,"/api/v1/notifications")).GetProperty("items").EnumerateArray().Any(x=>x.GetProperty("kind").GetString()=="Transfer"),"Transferência avisa a cliente");
  var reschedulePath=$"/api/v1/team/appointments/{Id(bookingForLink)}/reschedule";
  await Send(scopedOwner,HttpMethod.Post,reschedulePath,new{start=At(18),version=transferred.GetProperty("version")},409);
  var movedBooking=await Send(scopedOwner,HttpMethod.Post,reschedulePath,new{start=At(17,30),version=transferred.GetProperty("version")});
  Check(movedBooking.GetProperty("end").GetDateTimeOffset()==At(18)&&(await Get(trialBuyer,"/api/v1/notifications")).GetProperty("items").EnumerateArray().Any(x=>x.GetProperty("kind").GetString()=="Reschedule"),"Remarcação preserva duração, valida jornada e avisa a cliente");
  await Send(scopedOwner,HttpMethod.Delete,$"/api/v1/owner/memberships/{secondEmployee}",Version((await Get(scopedOwner,"/api/v1/owner/employees")).EnumerateArray().Single(x=>Id(x)==secondEmployee)),204);
  await Send(linkingStaff,HttpMethod.Get,"/api/v1/team/employees",expected:403);
  Check((await Get(linkingStaff,"/api/v1/auth/me")).GetProperty("id").ValueKind==JsonValueKind.String,"Remover profissional encerra somente o vínculo com a empresa");
  var companyId=(await Get(owner,"/api/v1/platform/businesses")).EnumerateArray().Single(x=>x.GetProperty("slug").GetString()=="studio-qa").GetProperty("id").GetInt32();
  var audits=await Get(owner,$"/api/v1/platform/records/audit?businessId={companyId}&q={Id(bookingForLink)}");
  Check(audits.EnumerateArray().Any(x=>x.GetProperty("name").GetString()=="Atendimento remarcado"&&x.GetProperty("actorId").ValueKind==JsonValueKind.String),"Auditoria registra autor, horário e campos alterados sem copiar observações");
  var staffAccountId=Id(await Get(linkingStaff,"/api/v1/auth/me"));
  var accountPath=$"/api/v1/platform/accounts/{staffAccountId}";
  await Send(linkingStaff,HttpMethod.Get,accountPath,expected:403);
  var editable=await Get(owner,accountPath);
  var deactivation=new{fullName=editable.GetProperty("fullName"),active=false,version=editable.GetProperty("version")};
  await Send(owner,HttpMethod.Put,accountPath+"?businessId=1",deactivation,204);
  await Send(owner,HttpMethod.Put,accountPath+"?businessId=1",deactivation,409);
  await Send(linkingStaff,HttpMethod.Get,"/api/v1/auth/me",expected:401);
  editable=await Get(owner,accountPath);
  await Send(owner,HttpMethod.Put,accountPath+"?businessId=1",new{fullName=editable.GetProperty("fullName"),active=true,version=editable.GetProperty("version")},204);
  using var reactivated=await Login("staff1");
  Check(Id(await Get(reactivated,"/api/v1/auth/me"))==staffAccountId,"Administração global desativa sessões, reativa a mesma conta e rejeita edição desatualizada");
  var webhookConfig=factory.Services.GetRequiredService<IConfiguration>();
  const string webhookToken="synthetic-test-kiwify-token-only";
  const string webhookBody="""
   {"order_id":"9b1c2d3e-0000-4000-8000-000000000001","order_status":"paid","webhook_event_type":"order_approved","subscription_id":"5f6e7d8c-0000-4000-8000-000000000001","Subscription":{"plan":{"id":"qa-plan"},"customer_access":{"access_until":"2026-12-31T03:00:00Z"}}}
   """;
  var webhookBytes=System.Text.Encoding.UTF8.GetBytes(webhookBody);
  var signature=Convert.ToHexStringLower(System.Security.Cryptography.HMACSHA1.HashData(System.Text.Encoding.UTF8.GetBytes(webhookToken),webhookBytes));
  async Task<HttpStatusCode> Webhook(string signed,string body=webhookBody)
  {
   using var content=new StringContent(body,System.Text.Encoding.UTF8,"application/json");
   using var result=await anonymous.PostAsync("/api/v1/webhooks/kiwify?signature="+signed,content);
   return result.StatusCode;
  }
  Check(await Webhook(signature)==HttpStatusCode.NotFound,"Webhook Kiwify fica desativado por padrão");
  webhookConfig["Kiwify:Enabled"]="true";
  webhookConfig["Kiwify:WebhookToken"]=webhookToken;
  Check(await Webhook(signature,webhookBody+" ")==HttpStatusCode.Unauthorized,"Webhook rejeita alterações no corpo assinado");
  var deliveries=await Task.WhenAll(Webhook(signature),Webhook(signature));
  await using(var verify=new NpgsqlConnection(connection)){
   await verify.OpenAsync();
   await using var count=new NpgsqlCommand("""SELECT count(*) FROM "KiwifyWebhookEvents" WHERE "PlanId"='qa-plan'""",verify);
   Check(deliveries.All(result=>result==HttpStatusCode.OK)&&(long)(await count.ExecuteScalarAsync())! ==1,"Webhook válido registra evento uma vez mesmo com reenvio concorrente");
  }
  const string professionalProduct="acfe6050-4387-41eb-85a0-43a3ebec8277";
  const string businessProduct="acfe6050-4387-41eb-85a0-43a3ebec8278";
  webhookConfig["Kiwify:Plans:professional:ProductId"]=professionalProduct;
  webhookConfig["Kiwify:Plans:business:ProductId"]=businessProduct;
  const string professionalWebhookToken="qa-separate-professional-webhook-token";
  const string businessWebhookToken="qa-separate-business-webhook-token";
  webhookConfig["Kiwify:Plans:professional:WebhookToken"]=professionalWebhookToken;
  webhookConfig["Kiwify:Plans:business:WebhookToken"]=businessWebhookToken;
  webhookConfig["Kiwify:Plans:professional:Checkout"]="https://pay.kiwify.com.br/qa";
  trialUser.DefaultRequestHeaders.Remove("X-Orbe-Business");
  trialUser.DefaultRequestHeaders.Add("X-Orbe-Business",personalTrial.GetProperty("slug").GetString());
  var checkout=await Send(trialUser,HttpMethod.Post,"/api/v1/owner/kiwify-checkout",new{});
  var checkoutUri=new Uri(checkout.GetProperty("url").GetString()!);
  var tracking=Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(checkoutUri.Query)["s1"].ToString();
  string Purchase(string kind,string status,string product=professionalProduct,string suffix="010",
   string email="trialcase@example.test",bool tracked=true,string? checkoutReference=null,string? subscriptionSuffix=null,DateTimeOffset? accessUntil=null)=>JsonSerializer.Serialize(new{
   order_id="9b1c2d3e-0000-4000-8000-000000000"+suffix,order_status=status,webhook_event_type=kind,
   subscription_id="5f6e7d8c-0000-4000-8000-000000000"+(subscriptionSuffix??suffix),
   Product=new{product_id=product},Subscription=new{customer_access=new{access_until=accessUntil??initialClock.AddDays(60)}},
   Customer=new{email},TrackingParameters=tracked?new{s1=checkoutReference??tracking}:null
  });
  Task<HttpStatusCode> Signed(string body)=>Webhook(Convert.ToHexStringLower(System.Security.Cryptography.HMACSHA1.HashData(
   System.Text.Encoding.UTF8.GetBytes(webhookToken),System.Text.Encoding.UTF8.GetBytes(body))),body);
  Task<HttpStatusCode> Scoped(string body,string token)=>Webhook(Convert.ToHexStringLower(System.Security.Cryptography.HMACSHA1.HashData(
   System.Text.Encoding.UTF8.GetBytes(token),System.Text.Encoding.UTF8.GetBytes(body))),body);
  var scopedPro=Purchase("order_approved","paid",suffix:"019",tracked:false);
  var scopedBusiness=Purchase("order_approved","paid",businessProduct,"020",tracked:false);
  Check(await Scoped(scopedPro,professionalWebhookToken)==HttpStatusCode.OK&&
   await Scoped(scopedBusiness,businessWebhookToken)==HttpStatusCode.OK,
   "URL compartilhada também valida os dois tokens e identifica o produto");
  var mismatched=Purchase("order_approved","paid",businessProduct,"021",tracked:false);
  await Scoped(mismatched,professionalWebhookToken);
  await using(var inspect=new NpgsqlConnection(connection)){
   await inspect.OpenAsync();
   await using var stored=new NpgsqlCommand("""
    SELECT count(*) FROM "KiwifyWebhookEvents" WHERE "OrderId"='9b1c2d3e-0000-4000-8000-000000000021'
    """,inspect);
   Check((long)(await stored.ExecuteScalarAsync())! ==0,"Token Profissional não registra evento do produto Empresas");
  }
  Check(await Signed(Purchase("order_approved","paid",businessProduct,"011"))==HttpStatusCode.OK&&
   !(await Get(trialUser,"/api/v1/team/access")).GetProperty("paid").GetBoolean(),"Produto Empresas não ativa checkout Profissional mesmo com a referência correta");
  Check(await Signed(Purchase("order_approved","paid"))==HttpStatusCode.OK&&
   (await Get(trialUser,"/api/v1/team/access")).GetProperty("paid").GetBoolean(),"Compra do produto correto libera assinatura sem ID de plano");
  Check(await Signed(Purchase("order_refunded","refunded"))==HttpStatusCode.OK&&
   !(await Get(trialUser,"/api/v1/team/access")).GetProperty("paid").GetBoolean(),"Reembolso remove o acesso pago preservando o teste");
  webhookConfig["Kiwify:RecoveryKey"]="synthetic-kiwify-recovery-key-of-at-least-32-characters";
  const string purchaseEmail="checkout-only@example.test";
  Check(await Signed(Purchase("order_approved","paid",suffix:"012",email:purchaseEmail,tracked:false))==HttpStatusCode.OK,
   "Pagamento avulso válido fica disponível para confirmação");
  const string recoveryPath="/api/v1/kiwify-recovery";
  await Send(trialUser,HttpMethod.Post,recoveryPath+"/request",new{email=purchaseEmail,plan="professional"});
  var recoveryMail=factory.Mail.Items.Last(x=>x.Subject=="Confirme o vínculo da sua compra no Orbe");
  Check(recoveryMail.To==purchaseEmail,"Recuperação envia a confirmação ao e-mail do pagamento");
  var purchasedLink=new Uri(recoveryMail.Body.Split(' ').Last());
  var recoveryToken=Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(purchasedLink.Query)["token"].ToString();
  await Send(owner,HttpMethod.Post,recoveryPath+"/confirm",new{token=recoveryToken},400);
  Check(!(await Get(trialUser,"/api/v1/team/access")).GetProperty("paid").GetBoolean(),"Conta diferente não pode usar o link e o acesso aguarda confirmação");
  await Send(trialUser,HttpMethod.Post,recoveryPath+"/confirm",new{token=recoveryToken});
  await Send(trialUser,HttpMethod.Post,recoveryPath+"/confirm",new{token=recoveryToken},409);
  Check((await Get(trialUser,"/api/v1/team/access")).GetProperty("paid").GetBoolean(),"Vínculo confirmado libera a assinatura uma vez, mesmo com e-mails diferentes");
  using var directBusinessBuyer=await Client("directbusiness");
  const string companyPurchaseEmail="checkout-company@example.test";
  await Signed(Purchase("order_approved","paid",businessProduct,"013",companyPurchaseEmail,false));
  await Send(directBusinessBuyer,HttpMethod.Post,recoveryPath+"/request",new{email=companyPurchaseEmail,plan="business"});
  var companyMail=factory.Mail.Items.Last(x=>x.To==companyPurchaseEmail);
  var companyLink=new Uri(companyMail.Body.Split(' ').Last());
  var companyToken=Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(companyLink.Query)["token"].ToString();
  await Send(directBusinessBuyer,HttpMethod.Post,recoveryPath+"/confirm",new{token=companyToken},400);
  var directCompany=await Send(directBusinessBuyer,HttpMethod.Post,recoveryPath+"/confirm",new{token=companyToken,companyName="Empresa recuperada QA"});
  directBusinessBuyer.DefaultRequestHeaders.Add("X-Orbe-Business",directCompany.GetProperty("slug").GetString());
  var directAccess=await Get(directBusinessBuyer,"/api/v1/team/access");
  Check(directAccess.GetProperty("paid").GetBoolean()&&directAccess.GetProperty("agendaLimit").GetInt32()==5&&
   (await Get(directBusinessBuyer,"/api/v1/team/employees")).EnumerateArray().All(x=>!x.GetProperty("enabled").GetBoolean()),
   "Compra Empresas recuperada provisiona empresa sem avaliação prévia nem vaga consumida pelo administrador");
  webhookConfig["Kiwify:Plans:business:Checkout"]="https://pay.kiwify.com.br/qa-business";
  const string directPath="/api/v1/kiwify-direct";
  async Task<string> StartDirect(HttpClient buyer,string plan){
   var result=await Send(buyer,HttpMethod.Post,directPath+"/checkout",new{plan});
   return Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri(result.GetProperty("url").GetString()!).Query)["s1"].ToString();
  }
  using var payingPro=await Client("directpro");
  var proRef=await StartDirect(payingPro,"professional");
  Check(await StartDirect(payingPro,"professional")==proRef&&
   (await Get(payingPro,"/api/v1/businesses/mine")).GetArrayLength()==0,
   "Checkout direto Profissional reaproveita a referência e aguarda aprovação para criar a agenda");
  await Signed(Purchase("order_approved","paid",suffix:"014",email:"directpro@example.test",checkoutReference:proRef));
  var proState=await Get(payingPro,directPath+"/professional");
  payingPro.DefaultRequestHeaders.Add("X-Orbe-Business",proState.GetProperty("workspace").GetString());
  Check((await Get(payingPro,"/api/v1/team/access")).GetProperty("paid").GetBoolean()&&
   (await Get(payingPro,"/api/v1/team/employees")).EnumerateArray().Single().GetProperty("enabled").GetBoolean(),
   "Aprovação direta cria agenda pessoal ativa sem iniciar avaliação");
  factory.Clock.Now=initialClock.AddDays(60);
  await Signed(Purchase("subscription_late","waiting_payment",suffix:"022",tracked:false,subscriptionSuffix:"014"));
  using var latePro=await Login("directpro@example.test");
  latePro.DefaultRequestHeaders.Add("X-Orbe-Business",proState.GetProperty("workspace").GetString());
  var grace=await Get(latePro,"/api/v1/team/access");
  Check(grace.GetProperty("paid").GetBoolean()&&grace.GetProperty("renewalGraceUntil").GetDateTimeOffset()==initialClock.AddDays(65),
   "Atraso distingue os cinco dias de tolerância do período pago");
  factory.Clock.Now=initialClock.AddDays(65);
  using(var expiredPro=await Login("directpro@example.test")){
   expiredPro.DefaultRequestHeaders.Add("X-Orbe-Business",proState.GetProperty("workspace").GetString());
   Check((await Get(expiredPro,"/api/v1/team/access")).GetProperty("expired").GetBoolean(),"O acesso encerra no fim da tolerância de renovação");
   await Signed(Purchase("subscription_renewed","paid",suffix:"023",tracked:false,subscriptionSuffix:"014",accessUntil:initialClock.AddDays(90)));
   var renewed=await Get(expiredPro,"/api/v1/team/access");
   Check(renewed.GetProperty("paid").GetBoolean()&&renewed.GetProperty("renewalGraceUntil").ValueKind==JsonValueKind.Null,
    "Renovação aprovada restaura acesso e remove aviso de atraso");
  }
  factory.Clock.Now=initialClock;
  using var payingCompany=await Client("directcompany");
  var companyRef=await StartDirect(payingCompany,"business");
  await Send(payingCompany,HttpMethod.Post,directPath+"/company",new{companyName="Empresa direta QA"},409);
  await Signed(Purchase("order_approved","paid",businessProduct,"015","directcompany@example.test",checkoutReference:companyRef));
  Check((await Get(payingCompany,directPath+"/business")).GetProperty("pendingCompany").GetBoolean()&&
   (await Get(payingCompany,"/api/v1/businesses/mine")).GetArrayLength()==0,
   "Empresas confirmado fica aguardando nome sem provisionar empresa antecipadamente");
  var activatedCompany=await Send(payingCompany,HttpMethod.Post,directPath+"/company",new{companyName="Empresa direta QA"});
  payingCompany.DefaultRequestHeaders.Add("X-Orbe-Business",activatedCompany.GetProperty("workspace").GetString());
  Check((await Get(payingCompany,"/api/v1/team/access")).GetProperty("paid").GetBoolean()&&
   (await Get(payingCompany,"/api/v1/team/employees")).EnumerateArray().All(x=>!x.GetProperty("enabled").GetBoolean()),
   "Empresa criada após o pagamento recebe acesso sem ocupar vaga de agenda do administrador");
  using var existingCompanyBuyer=await Client("existingcompany");
  await Send(owner,HttpMethod.Post,"/api/v1/platform/businesses",new{name="Empresa anterior QA",slug="existing-company-qa",ownerUsername="existingcompany@example.test"});
  var companyChoicesPath=directPath+"/business/companies";
  var firstCompanyChoice=(await Get(existingCompanyBuyer,companyChoicesPath)).EnumerateArray().Single();
  var targetCompanyId=firstCompanyChoice.GetProperty("id").GetInt32();
  await Send(owner,HttpMethod.Post,"/api/v1/platform/businesses",new{name="Outra empresa QA",slug="second-existing-company-qa",ownerUsername="existingcompany@example.test"});
  Check((await Get(existingCompanyBuyer,companyChoicesPath)).GetArrayLength()==2,"Contratação lista somente as empresas administradas pela conta");
  using(var inCompany=await Login("existingcompany@example.test")){
   inCompany.DefaultRequestHeaders.Add("X-Orbe-Business","existing-company-qa");
   var existingEmployee=Id((await Get(inCompany,"/api/v1/team/employees")).EnumerateArray().Single());
   var savedAppointment=await Send(inCompany,HttpMethod.Post,"/api/v1/team/appointments",new{employeeId=existingEmployee,title="Histórico da empresa anterior",start=At(10),end=At(10,30),expectedCents=5000});
   var trackedCompanyRef=await StartDirect(existingCompanyBuyer,"business");
   await Send(existingCompanyBuyer,HttpMethod.Post,directPath+"/company",new{companyId=targetCompanyId},409);
   await Signed(Purchase("order_approved","paid",businessProduct,"024","existingcompany@example.test",checkoutReference:trackedCompanyRef));
   await Send(existingCompanyBuyer,HttpMethod.Post,directPath+"/company",new{companyId},403);
   await Send(existingCompanyBuyer,HttpMethod.Post,directPath+"/company",new{companyName="Não criar duplicata"},400);
   var selectedCompany=await Send(existingCompanyBuyer,HttpMethod.Post,directPath+"/company",new{companyId=targetCompanyId});
   var existingCompanyAccess=await Get(inCompany,"/api/v1/team/access");
   Check(selectedCompany.GetProperty("workspace").GetString()=="existing-company-qa"&&existingCompanyAccess.GetProperty("paid").GetBoolean()&&
    existingCompanyAccess.GetProperty("agendaLimit").GetInt32()==5&&
    Id(await Get(inCompany,"/api/v1/team/appointments/"+Id(savedAppointment)))==Id(savedAppointment)&&
    (await Get(existingCompanyBuyer,"/api/v1/businesses/mine")).GetArrayLength()==2,
    "Empresa existente recebe assinatura no mesmo endereço, sem duplicar equipe nem histórico");
  }
  var directoryStudio=(await Get(owner,"/api/v1/platform/businesses")).EnumerateArray().Single(x=>x.GetProperty("slug").GetString()=="studio-qa");
  var directoryPath=$"/api/v1/platform/businesses/{directoryStudio.GetProperty("id").GetInt32()}/visibility";
  var categoryChange=new{version=directoryStudio.GetProperty("version"),listed=true,independent=true};
  await Send(trialBuyer,HttpMethod.Put,directoryPath,categoryChange,403);
  var independentStudio=await Send(owner,HttpMethod.Put,directoryPath,categoryChange);
  var professionals=await Get(anonymous,"/api/v1/public/businesses?kind=professionals&q=studio-qa");
  Check(professionals.EnumerateArray().Any(x=>x.GetProperty("employeeId").GetString()==Id(destination))&&
   (await Get(anonymous,"/api/v1/public/businesses?kind=companies&q=studio-qa")).GetArrayLength()==0,
   "Busca separa autônomos de empresas e entrega o profissional para a reserva");
  await Send(owner,HttpMethod.Put,directoryPath,new{version=independentStudio.GetProperty("version"),listed=false});
  Check((await Get(anonymous,"/api/v1/public/businesses?kind=professionals&q=studio-qa")).GetArrayLength()==0,
   "Busca de autônomos preserva a privacidade de espaços ocultos");
  Console.WriteLine($"{checks} verificações HTTP/PostgreSQL passaram com dados exclusivamente sintéticos.");
 }
}
internal sealed class TestClock : TimeProvider {public DateTimeOffset Now=new(2026,11,2,6,0,0,TimeSpan.FromHours(-3));public override DateTimeOffset GetUtcNow()=>Now.ToUniversalTime();}
internal sealed class MailCapture : IEmailDelivery
{
 public ConcurrentQueue<(string To,string Subject,string Body)> Items {get;}=new();public bool Ready {get;set;}=true;
 public Task Send(string to,string subject,string body){Items.Enqueue((to,subject,body));return Task.CompletedTask;}
}
internal sealed class OrbeFactory(string connection,int authLimit=1000):WebApplicationFactory<global::Program>
{
 public ProbeCapture Probe {get;}=new();
 public TestClock Clock {get;}=new();public MailCapture Mail {get;}=new();
 protected override void ConfigureWebHost(IWebHostBuilder builder)
 {
  builder.UseEnvironment("Testing");
  builder.UseContentRoot(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../src/Orbe.Server")));
  builder.ConfigureAppConfiguration((_,c)=>c.AddInMemoryCollection(new Dictionary<string,string?>{{"ConnectionStrings:Orbe",connection},{"Owner:Email","owner@example.test"},{"Owner:Password","SyntheticPassword123"},{"PublicUrl","http://localhost"},{"Email:PublicUrl","https://agendaorbe.com.br"},{"Limits:AuthPerMinute",authLimit.ToString()},{"Limits:GlobalPerMinute","1000"},{"Trials:Enabled","true"}}));
  builder.ConfigureServices(s=>{s.RemoveAll<TimeProvider>();s.AddSingleton<TimeProvider>(Clock);s.RemoveAll<IEmailDelivery>();s.AddSingleton<IEmailDelivery>(Mail);s.RemoveAll<IConnectionProbe>();s.AddSingleton<IConnectionProbe>(Probe);});
 }
}
internal sealed class ProbeCapture:IConnectionProbe
{public Guid Result {get;set;}=Guid.NewGuid();public Task<Guid> Instance(string url,CancellationToken token)=>Task.FromResult(Result);}
