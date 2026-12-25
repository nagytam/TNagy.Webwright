using System.Text.RegularExpressions;
using TNagy.Webwright;
using static TNagy.Webwright.Assertions;

namespace TNagy.Webwright.Samples;

/// <summary>
/// Self-contained examples. Each serves its own pages through routes, so none of them needs a network connection.
/// Files they produce go to <paramref name="output"/>.
/// </summary>
public static class Examples
{
    public static IReadOnlyDictionary<string, Func<Playwright, Browser, string, Task>> All { get; } =
        new Dictionary<string, Func<Playwright, Browser, string, Task>>
        {
            ["quickstart"] = QuickstartAsync,
            ["forms"] = FormsAsync,
            ["network"] = NetworkAsync,
            ["popups-and-frames"] = PopupsAndFramesAsync,
            ["components"] = ComponentsAsync,
            ["mobile"] = MobileAsync,
            ["debugging"] = DebuggingAsync,
        };

    private const string Site = "https://shop.test";

    /// <summary>Answers requests for <see cref="Site"/> with the given pages, instead of a server.</summary>
    private static Task ServeAsync(BrowserContext context, Dictionary<string, string> pages) =>
        context.RouteAsync($"{Site}/**", route =>
        {
            var path = new Uri(route.Request.Url).AbsolutePath;
            return pages.TryGetValue(path, out var html)
                ? route.FulfillAsync(new RouteFulfillOptions { ContentType = "text/html; charset=utf-8", Body = html })
                : route.FulfillAsync(new RouteFulfillOptions { Status = 404, Body = "not found" });
        });

    /// <summary>Navigate, find elements the way a user would, and assert with automatic retries.</summary>
    private static async Task QuickstartAsync(Playwright playwright, Browser browser, string output)
    {
        await using var context = await browser.NewContextAsync(new BrowserNewContextOptions { BaseUrl = Site });
        await ServeAsync(context, new()
        {
            ["/"] = "<title>Shop</title><h1>Welcome</h1><a href='/about'>About us</a>",
            ["/about"] = "<title>About</title><h1>About us</h1>",
        });
        var page = await context.NewPageAsync();

        await page.GotoAsync("/");
        await page.GetByRole("link", new GetByRoleOptions { Name = "About us" }).ClickAsync();

        await Expect(page).ToHaveURLAsync(new Regex("/about$"));
        await Expect(page.GetByRole("heading")).ToHaveTextAsync("About us");
        Console.WriteLine($"  visited {page.Url}: \"{await page.TitleAsync()}\"");
    }

    /// <summary>Fill in a form. Actions wait for the element to be ready, so there are no sleeps.</summary>
    private static async Task FormsAsync(Playwright playwright, Browser browser, string output)
    {
        await using var context = await browser.NewContextAsync();
        var page = await context.NewPageAsync();
        await page.SetContentAsync("""
<form onsubmit="event.preventDefault(); setTimeout(() => result.textContent = 'Thanks, ' + name.value + '!', 200)">
  <label>Name <input id=name></label>
  <label>Plan <select id=plan><option value=free>Free</option><option value=pro>Professional</option></select></label>
  <label><input type=checkbox id=terms> I accept the terms</label>
  <button id=send disabled>Sign up</button>
</form>
<p id=result role=status></p>
<script>terms.onchange = () => send.disabled = !terms.checked;</script>
""");

        await page.GetByLabel("Name").FillAsync("Ada");
        await page.GetByLabel("Plan").SelectOptionAsync("Professional");
        await page.GetByLabel("I accept the terms").CheckAsync();
        await page.GetByRole("button", new GetByRoleOptions { Name = "Sign up" }).ClickAsync();

        // Soft assertions report every mismatch at once instead of stopping at the first.
        var soft = new SoftAssertions();
        await soft.Expect(page.GetByRole("status")).ToHaveTextAsync("Thanks, Ada!");
        await soft.Expect(page.Locator("#plan")).ToHaveValueAsync("pro");
        soft.AssertAll();
        Console.WriteLine($"  {await page.GetByRole("status").InnerTextAsync()}");
    }

    /// <summary>Change responses, wait for requests, and test an HTTP API from .NET.</summary>
    private static async Task NetworkAsync(Playwright playwright, Browser browser, string output)
    {
        await using var context = await browser.NewContextAsync();
        await ServeAsync(context, new()
        {
            ["/"] = """
<ul></ul>
<button onclick="fetch('/api/fruit').then(r => r.json()).then(all => document.querySelector('ul').innerHTML = all.map(f => `<li>${f}</li>`).join(''))">Load</button>
""",
        });
        // The most recently added route wins, so this one answers the API before the site's catch-all.
        await context.RouteAsync("**/api/fruit", route => route.FulfillAsync(new RouteFulfillOptions { Json = new[] { "apple", "banana" } }));
        // A handler that throws only shows as a failed request unless someone listens.
        context.RouteHandlerFailed += failure => Console.WriteLine($"  handler failed: {failure.Exception.Message}");
        var page = await context.NewPageAsync();
        await page.GotoAsync($"{Site}/");

        var response = await page.RunAndWaitForResponseAsync(
            () => page.GetByRole("button").ClickAsync(), "**/api/fruit");

        await Expect(page.GetByRole("listitem")).ToHaveTextAsync(["apple", "banana"]);
        Console.WriteLine($"  {response.Status} {response.Url} -> {string.Join(", ", await page.GetByRole("listitem").AllInnerTextsAsync())}");
    }

    /// <summary>Work with a window the page opens and with the content of an iframe.</summary>
    private static async Task PopupsAndFramesAsync(Playwright playwright, Browser browser, string output)
    {
        await using var context = await browser.NewContextAsync();
        await ServeAsync(context, new()
        {
            ["/"] = "<a href='/help' target=_blank>Help</a><iframe src='/pay' title=Payment></iframe>",
            ["/help"] = "<title>Help</title><h1>How can we help?</h1>",
            ["/pay"] = "<label>Card <input></label><button onclick=\"this.textContent = 'Paid'\">Pay</button>",
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync($"{Site}/");

        var popup = await page.RunAndWaitForPopupAsync(() => page.GetByRole("link", new GetByRoleOptions { Name = "Help" }).ClickAsync());
        await Expect(popup).ToHaveTitleAsync("Help");
        await popup.CloseAsync();

        var payment = page.FrameLocator("iframe[title=Payment]");
        await payment.GetByLabel("Card").FillAsync("4242 4242 4242 4242");
        await payment.GetByRole("button").ClickAsync();
        await Expect(payment.GetByRole("button")).ToHaveTextAsync("Paid");
        Console.WriteLine("  read the popup and paid inside the frame");
    }

    /// <summary>
    /// Write a helper once and use it wherever its markup appears: the page, one part of it, or an iframe.
    /// </summary>
    private static async Task ComponentsAsync(Playwright playwright, Browser browser, string output)
    {
        const string search = "<label>Search <input></label><button onclick=\"this.nextElementSibling.textContent = 'Results for ' + this.parentNode.querySelector('input').value\">Go</button><p role=status></p>";
        await using var context = await browser.NewContextAsync();
        await ServeAsync(context, new()
        {
            ["/"] = $"<header>{search}</header><main>{search}</main><iframe src='/embedded' title=Help></iframe>",
            ["/embedded"] = search,
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync($"{Site}/");

        await SearchAsync(page.Locator("header"), "shoes");
        await SearchAsync(page.Locator("main"), "hats");
        await SearchAsync(page.FrameLocator("iframe[title=Help]"), "returns");
        Console.WriteLine("  one helper searched the header, the main area and the frame");
    }

    private static async Task SearchAsync(ILocatorScope area, string term)
    {
        await area.GetByLabel("Search").FillAsync(term);
        await area.GetByRole("button", new GetByRoleOptions { Name = "Go" }).ClickAsync();
        await Expect(area.GetByRole("status")).ToHaveTextAsync($"Results for {term}");
    }

    /// <summary>Emulate a phone: screen size, touch, user agent, dark color scheme and location.</summary>
    private static async Task MobileAsync(Playwright playwright, Browser browser, string output)
    {
        var options = playwright.Devices["iPhone 13"];
        options.ColorScheme = ColorScheme.Dark;
        options.Geolocation = new Geolocation(47.4979, 19.0402);
        options.Permissions = ["geolocation"];
        await using var context = await browser.NewContextAsync(options);
        await ServeAsync(context, new()
        {
            ["/"] = """
<meta name=viewport content="width=device-width">
<style>@media (prefers-color-scheme: dark) { body { background: #111; color: #eee } }</style>
<button onclick="navigator.geolocation.getCurrentPosition(p => out.textContent = p.coords.latitude.toFixed(2) + ', ' + p.coords.longitude.toFixed(2))">Where am I?</button>
<p id=out></p>
""",
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync($"{Site}/");

        await page.GetByRole("button").TapAsync();

        await Expect(page.Locator("#out")).ToHaveTextAsync("47.50, 19.04");
        var file = Path.Combine(output, "mobile.png");
        await page.ScreenshotAsync(new ScreenshotOptions { Path = file });
        Console.WriteLine($"  {await page.EvaluateAsync<int>("innerWidth")} px wide, screenshot in {file}");
    }

    /// <summary>Collect what helps to find out why a test failed: console, page errors and a trace.</summary>
    private static async Task DebuggingAsync(Playwright playwright, Browser browser, string output)
    {
        await using var context = await browser.NewContextAsync();
        await context.Tracing.StartAsync(new ContextTracingOptions { Title = "debugging example" });
        var page = await context.NewPageAsync();
        var problems = new List<string>();
        var reported = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        page.ConsoleMessageReceived += message => problems.Add($"console.{message.Type}: {message.Text}");
        page.PageError += error =>
        {
            problems.Add($"uncaught: {error.Message}");
            reported.TrySetResult();
        };

        await page.SetContentAsync("<button onclick=\"console.warn('about to fail'); missing()\">Break it</button>");
        await page.GetByRole("button").ClickAsync();
        await reported.Task.WaitAsync(TimeSpan.FromSeconds(10));

        var file = Path.Combine(output, "trace.html");
        await context.Tracing.StopAsync(file);
        problems.ForEach(p => Console.WriteLine($"  {p}"));
        Console.WriteLine($"  open {file} in a browser to step through the run");
    }
}
