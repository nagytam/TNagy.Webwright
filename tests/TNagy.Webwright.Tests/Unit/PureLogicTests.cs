using System.Text.Json;
using TNagy.Webwright.Internal;

namespace TNagy.Webwright.Tests.Unit;

[TestClass]
public class LocatorStepParsingTests
{
    [TestMethod]
    public void PlainSelector_IsCss()
    {
        var step = LocatorStep.ParseSelector("div.card > a");
        Assert.AreEqual("css", step.Kind);
        Assert.AreEqual("div.card > a", step.Value);
    }

    [TestMethod]
    public void CssPrefix_IsStripped()
    {
        var step = LocatorStep.ParseSelector("css=#main");
        Assert.AreEqual("css", step.Kind);
        Assert.AreEqual("#main", step.Value);
    }

    [TestMethod]
    public void XPathPrefix_IsXPath()
    {
        var step = LocatorStep.ParseSelector("xpath=//button[1]");
        Assert.AreEqual("xpath", step.Kind);
        Assert.AreEqual("//button[1]", step.Value);
    }

    [TestMethod]
    public void BareXPath_IsDetected()
    {
        Assert.AreEqual("xpath", LocatorStep.ParseSelector("//div").Kind);
        Assert.AreEqual("xpath", LocatorStep.ParseSelector("(//div)[2]").Kind);
    }

    [TestMethod]
    public void TextPrefix_IsNonExactUnlessQuoted()
    {
        var loose = LocatorStep.ParseSelector("text=Sign in");
        Assert.AreEqual("text", loose.Kind);
        Assert.AreEqual("Sign in", loose.Value);
        Assert.IsFalse(loose.Exact);

        var exact = LocatorStep.ParseSelector("text=\"Sign in\"");
        Assert.AreEqual("Sign in", exact.Value);
        Assert.IsTrue(exact.Exact);
    }

    [TestMethod]
    public void EmptySelector_Throws()
    {
        Assert.Throws<ArgumentException>(() => LocatorStep.ParseSelector("   "));
    }

    [TestMethod]
    public void Describe_RendersEachKind()
    {
        Assert.AreEqual("css=div", LocatorStep.ParseSelector("div").Describe());
        Assert.AreEqual("getByRole(\"button\")", new LocatorStep("role", Role: "button").Describe());
        Assert.AreEqual("getByRole(\"button\", name: \"Save\")", new LocatorStep("role", Role: "button", Name: "Save").Describe());
        Assert.AreEqual("nth(2)", new LocatorStep("nth", Index: 2).Describe());
        Assert.AreEqual("last()", new LocatorStep("nth", Index: -1).Describe());
        Assert.AreEqual("filter(hasText: \"x\")", new LocatorStep("filter", HasText: "x").Describe());
    }

    [TestMethod]
    public void Steps_SerializeToCamelCaseJsonWithoutNulls()
    {
        var json = JsonSerializer.Serialize(new[] { new LocatorStep("role", Role: "link", Exact: true) }, Json.Options);
        using var doc = JsonDocument.Parse(json);
        var step = doc.RootElement[0];

        Assert.AreEqual("role", step.GetProperty("kind").GetString());
        Assert.AreEqual("link", step.GetProperty("role").GetString());
        Assert.IsTrue(step.GetProperty("exact").GetBoolean());
        Assert.IsFalse(step.TryGetProperty("name", out _), "null properties are omitted");
        Assert.IsFalse(step.TryGetProperty("hasText", out _));
    }
}

[TestClass]
public class KeyDefinitionTests
{
    [TestMethod]
    [DataRow("Enter", "Enter", 13)]
    [DataRow("Tab", "Tab", 9)]
    [DataRow("Escape", "Escape", 27)]
    [DataRow("ArrowLeft", "ArrowLeft", 37)]
    [DataRow("F5", "F5", 116)]
    [DataRow("Backspace", "Backspace", 8)]
    public void NamedKeys_HaveProtocolKeyCodes(string name, string expectedKey, int expectedCode)
    {
        var definition = KeyDefinitions.Resolve(name);
        Assert.AreEqual(expectedKey, definition.Key);
        Assert.AreEqual(expectedCode, definition.KeyCode);
    }

    [TestMethod]
    public void KeyNamesAreCaseInsensitive()
    {
        Assert.AreEqual(KeyDefinitions.Resolve("ArrowDown").KeyCode, KeyDefinitions.Resolve("arrowdown").KeyCode);
    }

    [TestMethod]
    public void Aliases_ResolveToTheSameKey()
    {
        Assert.AreEqual(KeyDefinitions.Resolve("Enter").KeyCode, KeyDefinitions.Resolve("Return").KeyCode);
        Assert.AreEqual(KeyDefinitions.Resolve("Escape").KeyCode, KeyDefinitions.Resolve("Esc").KeyCode);
        Assert.AreEqual(KeyModifiers.Control, KeyDefinitions.Resolve("Ctrl").Modifier);
        Assert.AreEqual(KeyModifiers.Meta, KeyDefinitions.Resolve("Cmd").Modifier);
    }

    [TestMethod]
    public void Letters_UseUpperCaseKeyCodeAndCodeName()
    {
        var lower = KeyDefinitions.Resolve("a");
        Assert.AreEqual("a", lower.Key);
        Assert.AreEqual("KeyA", lower.Code);
        Assert.AreEqual(65, lower.KeyCode);
        Assert.AreEqual("a", lower.Text);

        var upper = KeyDefinitions.Resolve("Z");
        Assert.AreEqual("KeyZ", upper.Code);
        Assert.AreEqual(90, upper.KeyCode);
    }

    [TestMethod]
    public void Digits_UseDigitCodeNames()
    {
        var digit = KeyDefinitions.Resolve("7");
        Assert.AreEqual("Digit7", digit.Code);
        Assert.AreEqual(55, digit.KeyCode);
    }

    [TestMethod]
    public void Space_HasSpaceTextAndCode()
    {
        var space = KeyDefinitions.Resolve(" ");
        Assert.AreEqual("Space", space.Code);
        Assert.AreEqual(" ", space.Text);
    }

    [TestMethod]
    public void Enter_ProducesCarriageReturnText()
    {
        Assert.AreEqual("\r", KeyDefinitions.Resolve("Enter").Text);
    }

    [TestMethod]
    public void ModifierKeys_CarryTheirModifierFlag()
    {
        Assert.AreEqual(KeyModifiers.Shift, KeyDefinitions.Resolve("Shift").Modifier);
        Assert.AreEqual(KeyModifiers.Alt, KeyDefinitions.Resolve("Alt").Modifier);
        Assert.AreEqual(KeyModifiers.None, KeyDefinitions.Resolve("a").Modifier);
    }

    [TestMethod]
    public void UnknownKeyName_Throws()
    {
        Assert.Throws<ArgumentException>(() => KeyDefinitions.Resolve("NotAKey"));
    }

    [TestMethod]
    public void HasDefinition_IsTrueForPrintableAsciiAndLineBreaks()
    {
        Assert.IsTrue(KeyDefinitions.HasDefinition('a'));
        Assert.IsTrue(KeyDefinitions.HasDefinition('~'));
        Assert.IsTrue(KeyDefinitions.HasDefinition('\n'));
        Assert.IsFalse(KeyDefinitions.HasDefinition('\u4e00'));
    }
}

[TestClass]
public class LaunchArgumentTests
{
    private static IReadOnlyList<string> Build(BrowserTypeLaunchOptions options) =>
        TNagy.Webwright.BrowserType.BuildArguments(options, "/tmp/profile");

    [TestMethod]
    public void Headless_IsOnByDefault()
    {
        Assert.IsTrue(new BrowserTypeLaunchOptions().Headless);
        CollectionAssert.Contains(Build(new BrowserTypeLaunchOptions()).ToList(), "--headless");
    }

    [TestMethod]
    public void HeadedMode_OmitsHeadlessSwitch()
    {
        var args = Build(new BrowserTypeLaunchOptions { Headless = false });
        CollectionAssert.DoesNotContain(args.ToList(), "--headless");
    }

    [TestMethod]
    public void RemoteDebuggingOnRandomPort_AndProfileDirectory()
    {
        var args = Build(new BrowserTypeLaunchOptions());
        CollectionAssert.Contains(args.ToList(), "--remote-debugging-port=0");
        CollectionAssert.Contains(args.ToList(), "--user-data-dir=/tmp/profile");
    }

    [TestMethod]
    public void Sandbox_IsKeptUnlessDisabled()
    {
        CollectionAssert.DoesNotContain(Build(new BrowserTypeLaunchOptions()).ToList(), "--no-sandbox");
        CollectionAssert.Contains(Build(new BrowserTypeLaunchOptions { ChromiumSandbox = false }).ToList(), "--no-sandbox");
    }

    [TestMethod]
    public void CustomArgs_AreAppendedLast()
    {
        var options = new BrowserTypeLaunchOptions();
        options.Args.Add("--window-size=800,600");
        Assert.AreEqual("--window-size=800,600", Build(options).Last());
    }
}

[DoNotParallelize]
[TestClass]
public class ChromeExecutableTests
{
    private string? _saved;

    [TestInitialize]
    public void Save() => _saved = Environment.GetEnvironmentVariable(ChromeExecutable.EnvironmentVariable);

    [TestCleanup]
    public void Restore() => Environment.SetEnvironmentVariable(ChromeExecutable.EnvironmentVariable, _saved);

    [TestMethod]
    public void ExplicitPath_ThatDoesNotExist_Throws()
    {
        var missing = Path.Combine(Path.GetTempPath(), "definitely-not-here-" + Guid.NewGuid());
        Assert.Throws<BrowserNotFoundException>(() => ChromeExecutable.Resolve(missing));
    }

    [TestMethod]
    public void EnvironmentVariable_PointingNowhere_Throws()
    {
        Environment.SetEnvironmentVariable(ChromeExecutable.EnvironmentVariable, Path.Combine(Path.GetTempPath(), "missing-" + Guid.NewGuid()));
        var ex = Assert.Throws<BrowserNotFoundException>(() => ChromeExecutable.Resolve(null));
        StringAssert.Contains(ex.Message, ChromeExecutable.EnvironmentVariable);
    }

    [TestMethod]
    public void ExplicitPath_ThatExists_IsReturnedAsIs()
    {
        var file = Path.GetTempFileName();
        try
        {
            Assert.AreEqual(file, ChromeExecutable.Resolve(file));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [TestMethod]
    public void CandidatePaths_AreNotEmpty_ForThisPlatform()
    {
        Assert.IsTrue(ChromeExecutable.CandidatePaths().Any());
    }
}

[TestClass]
public class WaiterTests
{
    [TestMethod]
    public async Task PollAsync_ReturnsWhenAttemptIsDone()
    {
        var calls = 0;
        var result = await Waiter.PollAsync<string>(_ =>
        {
            calls++;
            return Task.FromResult(calls < 3 ? Attempt<string>.Pending("not yet") : Attempt<string>.Done("ready"));
        }, timeoutMs: 5_000, description: "polling");

        Assert.AreEqual("ready", result);
        Assert.AreEqual(3, calls);
    }

    [TestMethod]
    public async Task PollAsync_TimesOut_WithTheLastState()
    {
        var ex = await Assert.ThrowsAsync<WebwrightTimeoutException>(() =>
            Waiter.PollAsync<bool>(_ => Task.FromResult(Attempt<bool>.Pending("still hidden")), timeoutMs: 150, description: "waiting for thing"));

        StringAssert.Contains(ex.Message, "waiting for thing");
        StringAssert.Contains(ex.Message, "still hidden");
    }

    [TestMethod]
    public async Task PollAsync_UsesCustomTimeoutException()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Waiter.PollAsync<bool>(
                _ => Task.FromResult(Attempt<bool>.Pending("x")),
                timeoutMs: 50,
                description: "d",
                onTimeout: message => new InvalidOperationException(message)));
    }

    [TestMethod]
    public async Task PollAsync_HonoursCancellation()
    {
        using var cts = new CancellationTokenSource(50);
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            Waiter.PollAsync<bool>(_ => Task.FromResult(Attempt<bool>.Pending("x")), timeoutMs: 0, description: "forever", cancellationToken: cts.Token));
    }

    [TestMethod]
    public async Task WithTimeoutAsync_ConvertsTimeoutToWebwrightTimeout()
    {
        await Assert.ThrowsAsync<WebwrightTimeoutException>(() =>
            Waiter.WithTimeoutAsync(50, "slow operation", async ct => await Task.Delay(Timeout.Infinite, ct)));
    }

    [TestMethod]
    public async Task WithTimeoutAsync_PropagatesCallerCancellation()
    {
        using var cts = new CancellationTokenSource(20);
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            Waiter.WithTimeoutAsync(10_000, "op", async ct => await Task.Delay(Timeout.Infinite, ct), cts.Token));
    }

    [TestMethod]
    public async Task WithTimeoutAsync_CompletesNormally_WhenFast()
    {
        var ran = false;
        await Waiter.WithTimeoutAsync(5_000, "fast", _ => { ran = true; return Task.CompletedTask; });
        Assert.IsTrue(ran);
    }
}

[TestClass]
public class AttemptTests
{
    [TestMethod]
    public void Done_CarriesValue_AndPending_CarriesState()
    {
        var done = Attempt<int>.Done(7);
        Assert.IsTrue(done.IsDone);
        Assert.AreEqual(7, done.Value);

        var pending = Attempt<int>.Pending("waiting");
        Assert.IsFalse(pending.IsDone);
        Assert.AreEqual("waiting", pending.State);
    }
}
