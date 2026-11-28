using System.Globalization;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using PalletPacker.Web;

// Numeri e date in formato italiano, come nell'app desktop.
var it = CultureInfo.GetCultureInfo("it-IT");
CultureInfo.DefaultThreadCurrentCulture = it;
CultureInfo.DefaultThreadCurrentUICulture = it;
CultureInfo.CurrentCulture = it;
CultureInfo.CurrentUICulture = it;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

await builder.Build().RunAsync();
