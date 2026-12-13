using beinx.db;
using beinx.pwa;
using BlazorInvoice.Pdf;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.JSInterop;
using pax.BBToast;
using pax.BlazorChartJs;
using System.Globalization;

[assembly: System.Runtime.Versioning.SupportedOSPlatform("browser")]

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

builder.Services.AddScoped(sp => new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) });

builder.Services.AddLocalization();
builder.Services.AddValidation();

var baseUri = builder.Services
    .BuildServiceProvider()
    .GetRequiredService<NavigationManager>()
    .BaseUri;

builder.Services.AddChartJs(o =>
{
    o.ChartJsLocation = $"{baseUri}_content/beinx.web/js/chart.umd.min.js?v=4.6.2";
    o.ChartJsPluginDatalabelsLocation = $"{baseUri}_content/beinx.web/js/chartjs-plugin-datalabels.js?v=2.2.0";
});

builder.Services.AddBeinxDbServices(new Uri(builder.HostEnvironment.BaseAddress).AbsolutePath);
builder.Services.AddBbToast();
builder.Services.AddPdfGenerator();

var host = builder.Build();

const string defaultCulture = "en-US";

var js = host.Services.GetRequiredService<IJSRuntime>();
var result = await js.InvokeAsync<string>("blazorCulture.get");
var culture = CultureInfo.GetCultureInfo(result ?? defaultCulture);

if (result == null)
{
    await js.InvokeVoidAsync("blazorCulture.set", defaultCulture);
}

CultureInfo.DefaultThreadCurrentCulture = culture;
CultureInfo.DefaultThreadCurrentUICulture = culture;

await host.RunAsync();
