using Agenda.Core;
using Orbe.Cloud.Core;

namespace Agenda.App;

internal static class AppEnvironment
{
#if ORBE_TEST
 internal static bool IsTest=>true;
 internal const string BootstrapUrl="http://127.0.0.1:5188";
 internal const string PortalUrl=BootstrapUrl;

 internal static async Task<SharedConnection> Discover(string? bootstrap=null)
 {
  var connection=await CloudRouting.Discover(bootstrap:BootstrapUrl);
  if(!Uri.TryCreate(connection.ApiUrl,UriKind.Absolute,out var address)||!address.IsLoopback)
   throw new InvalidOperationException("O Orbe Teste exige um servidor de teste local.");
  return connection;
 }
#else
 internal static bool IsTest=>false;
 internal const string BootstrapUrl=CloudApi.DefaultUrl;
 internal const string PortalUrl=CloudRouting.PortalUrl;
 internal static Task<SharedConnection> Discover(string? bootstrap=null)=>CloudRouting.Discover(bootstrap:bootstrap??BootstrapUrl);
#endif
}
