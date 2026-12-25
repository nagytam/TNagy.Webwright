namespace TNagy.Webwright;

// Implementations of IPlaywright whose results are typed as interfaces.
public sealed partial class Playwright
{
    IBrowserType IPlaywright.Chromium => Chromium;
}
