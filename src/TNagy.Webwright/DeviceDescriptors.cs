namespace TNagy.Webwright;

/// <summary>
/// Ready-made context options for common devices, obtained from <see cref="Playwright.Devices"/>. They emulate the
/// device's screen, touch support and User-Agent in Chromium; they do not make it behave like another engine.
/// </summary>
public sealed class DeviceDescriptors
{
    private const string Mac = "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.4 Safari/605.1.15";

    private static readonly Dictionary<string, Device> Known = Build();

    internal DeviceDescriptors()
    {
    }

    public IReadOnlyCollection<string> Names => Known.Keys;

    /// <summary>A new set of options for the device, free to change.</summary>
    public BrowserNewContextOptions this[string name] => Known.TryGetValue(name, out var device)
        ? new BrowserNewContextOptions
        {
            ViewportSize = device.Viewport,
            ScreenSize = device.Screen,
            DeviceScaleFactor = device.Scale,
            IsMobile = device.Mobile,
            HasTouch = device.Mobile,
            UserAgent = device.UserAgent,
        }
        : throw new ArgumentException($"Unknown device \"{name}\". Known devices: {string.Join(", ", Known.Keys)}.", nameof(name));

    private static Dictionary<string, Device> Build()
    {
        static string IPhone(string os, string version) =>
            $"Mozilla/5.0 (iPhone; CPU iPhone OS {os} like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/{version} Mobile/15E148 Safari/604.1";
        static string Android(string os, string model, bool phone = true) =>
            $"Mozilla/5.0 (Linux; Android {os}; {model}) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 {(phone ? "Mobile " : string.Empty)}Safari/537.36";

        var portrait = new Dictionary<string, Device>
        {
            ["iPhone SE"] = new(new(320, 568), null, 2, true, IPhone("10_3_1", "10.0")),
            ["iPhone 13"] = new(new(390, 664), new(390, 844), 3, true, IPhone("15_0", "15.0")),
            ["iPhone 13 Pro Max"] = new(new(428, 746), new(428, 926), 3, true, IPhone("15_0", "15.0")),
            ["iPhone 15"] = new(new(393, 659), new(393, 852), 3, true, IPhone("17_0", "17.0")),
            ["Pixel 5"] = new(new(393, 727), new(393, 851), 2.75, true, Android("11", "Pixel 5")),
            ["Pixel 7"] = new(new(412, 839), new(412, 915), 2.625, true, Android("14", "Pixel 7")),
            ["Galaxy S9+"] = new(new(320, 658), null, 4.5, true, Android("8.0.0", "SM-G965U")),
            ["Galaxy S24"] = new(new(360, 780), null, 3, true, Android("14", "SM-S921U")),
            ["iPad Mini"] = new(new(768, 1024), null, 2, true, Mac),
            ["iPad Pro 11"] = new(new(834, 1194), null, 2, true, Mac),
            ["Galaxy Tab S4"] = new(new(712, 1138), null, 2.25, true, Android("8.1.0", "SM-T837A", phone: false)),
        };
        var devices = new Dictionary<string, Device>(portrait);
        foreach (var (name, device) in portrait)
        {
            var screen = device.Screen ?? device.Viewport;
            devices[name + " landscape"] = device with
            {
                Viewport = new(device.Viewport.Height, device.Viewport.Width),
                Screen = new(screen.Height, screen.Width),
            };
        }

        devices["Desktop Chrome"] = new(new(1280, 720), new(1920, 1080), 1, false, null);
        devices["Desktop Chrome HiDPI"] = new(new(1280, 720), new(1792, 1120), 2, false, null);
        return devices;
    }

    private sealed record Device(ViewportSize Viewport, ViewportSize? Screen, double Scale, bool Mobile, string? UserAgent);
}
