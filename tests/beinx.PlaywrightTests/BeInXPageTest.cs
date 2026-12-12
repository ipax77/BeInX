using Microsoft.Playwright;
using Microsoft.Playwright.MSTest;

namespace beinx.PlaywrightTests;

public abstract class BeInXPageTest : PageTest
{
    protected static string AppUrl => Environment.GetEnvironmentVariable("BEINX_URL") ?? "http://localhost:5150/";

    [TestInitialize]
    public void ConfigureStartupTimeout() => Assertions.SetDefaultExpectTimeout(15000);

    public override BrowserNewContextOptions ContextOptions() => new()
    {
        ViewportSize = new() { Width = 1600, Height = 950 },
        Locale = "en-US"
    };
}
