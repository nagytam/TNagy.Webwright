using TNagy.Webwright;
using TNagy.Webwright.Samples;

// dotnet run --project samples/TNagy.Webwright.Samples              runs every example
// dotnet run --project samples/TNagy.Webwright.Samples -- forms     runs one
// Add --headed to watch.
var headed = args.Contains("--headed");
var names = args.Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToArray();
if (names.Except(Examples.All.Keys).FirstOrDefault() is { } unknown)
{
    Console.Error.WriteLine($"Unknown example \"{unknown}\". Available: {string.Join(", ", Examples.All.Keys)}.");
    return 1;
}

var output = Directory.CreateDirectory("sample-output").FullName;
await using var playwright = await Playwright.CreateAsync();
await using var browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Headless = !headed });
foreach (var name in names.Length > 0 ? names : [.. Examples.All.Keys])
{
    Console.WriteLine(name);
    await Examples.All[name](playwright, browser, output);
}

return 0;
