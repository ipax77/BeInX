using beinx.db;
using beinx.loc;
using beinx.pwa;
using beinx.pdf;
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

var js = host.Services.GetRequiredService<IJSRuntime>();
var initialLanguage = await js.InvokeAsync<string>("blazorCulture.get");
AppCulture.Apply(AppCulture.Find(initialLanguage) ?? CultureInfo.GetCultureInfo("en"));

await host.RunAsync();
