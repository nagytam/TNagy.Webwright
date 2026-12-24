using System.Security.Cryptography;
using System.Text.Json;
using TNagy.Webwright.Internal;

namespace TNagy.Webwright.Tests.Unit;

[TestClass]
public class NetworkPresetTests
{
    [TestMethod]
    public void Unthrottled_HasNoLimitsAndNoLatency()
    {
        var c = NetworkPresets.Unthrottled;
        Assert.IsFalse(c.Offline);
        Assert.AreEqual(0, c.LatencyMs);
        Assert.AreEqual(-1, c.DownloadBytesPerSecond);
        Assert.AreEqual(-1, c.UploadBytesPerSecond);
    }

    [TestMethod]
    public void Offline_IsOfflineWithZeroThroughput()
    {
        var c = NetworkPresets.Offline;
        Assert.IsTrue(c.Offline);
        Assert.AreEqual(0, c.DownloadBytesPerSecond);
    }

    [TestMethod]
    public void Slow3G_MatchesChromeDevToolsPreset()
    {
        var c = NetworkPresets.Slow3G;
        Assert.AreEqual(2000, c.LatencyMs);
        Assert.AreEqual(50_000, c.DownloadBytesPerSecond, "400 Kbps");
    }

    [TestMethod]
    public void Fast3G_IsFasterThanSlow3G()
    {
        Assert.IsTrue(NetworkPresets.Fast3G.DownloadBytesPerSecond > NetworkPresets.Slow3G.DownloadBytesPerSecond);
        Assert.IsTrue(NetworkPresets.Fast3G.LatencyMs < NetworkPresets.Slow3G.LatencyMs);
    }
}

[TestClass]
public class JsCoverageMathTests
{
    [TestMethod]
    public void NestedRangesOverrideTheirParent()
    {
        // Function covers 0..100 (executed), an inner block 10..20 was never run.
        var entry = JsCoverageMath.Compute("app.js", new[] { (0, 100, 1), (10, 20, 0) });
        Assert.AreEqual(100, entry.TotalBytes);
        Assert.AreEqual(90, entry.UsedBytes);
        Assert.AreEqual(10, entry.UnusedBytes);
    }

    [TestMethod]
    public void EverythingUnexecuted_IsFullyUnused()
    {
        var entry = JsCoverageMath.Compute("x.js", new[] { (0, 50, 0) });
        Assert.AreEqual(0, entry.UsedBytes);
        Assert.AreEqual(50, entry.UnusedBytes);
    }

    [TestMethod]
    public void FromProfile_SkipsInlineAndInternalScripts()
    {
        using var doc = JsonDocument.Parse("""
[
 {"url":"","functions":[{"ranges":[{"startOffset":0,"endOffset":10,"count":1}]}]},
 {"url":"webwright-internal.js","functions":[{"ranges":[{"startOffset":0,"endOffset":10,"count":1}]}]},
 {"url":"http://localhost/app.js","functions":[{"ranges":[{"startOffset":0,"endOffset":10,"count":1},{"startOffset":5,"endOffset":8,"count":0}]}]}
]
""");
        var entries = JsCoverageMath.FromProfile(doc.RootElement).ToList();
        Assert.AreEqual(1, entries.Count);
        Assert.AreEqual("http://localhost/app.js", entries[0].Url);
        Assert.AreEqual(7, entries[0].UsedBytes);
    }

    [TestMethod]
    public void EngineSourceUrl_IsEmbeddedInTheInjectedScript()
    {
        StringAssert.Contains(PageScript.Source, "//# sourceURL=" + PageScript.SourceUrl);
    }
}

[TestClass]
public class CssCoverageMathTests
{
    [TestMethod]
    public void RuleUsage_IsGroupedBySheetWithUrls()
    {
        using var doc = JsonDocument.Parse("""
[
 {"styleSheetId":"1","startOffset":0,"endOffset":10,"used":true},
 {"styleSheetId":"1","startOffset":10,"endOffset":20,"used":false},
 {"styleSheetId":"1","startOffset":20,"endOffset":30,"used":false},
 {"styleSheetId":"2","startOffset":0,"endOffset":5,"used":true}
]
""");
        var urls = new Dictionary<string, string> { ["1"] = "http://localhost/a.css", ["2"] = "" };
        var entries = CssCoverageMath.FromRuleUsage(doc.RootElement, urls).ToDictionary(e => e.StyleSheetUrl);

        Assert.AreEqual(3, entries["http://localhost/a.css"].TotalRules);
        Assert.AreEqual(1, entries["http://localhost/a.css"].UsedRules);
        Assert.AreEqual(2, entries["http://localhost/a.css"].UnusedRules);
        Assert.AreEqual(1, entries[""].UsedRules);
    }
}

[TestClass]
public class AccessibilityTreeTests
{
    private static JsonDocument Nodes(string json) => JsonDocument.Parse(json);

    [TestMethod]
    public void BuildTree_NestsChildrenAndReadsRoleAndName()
    {
        using var doc = Nodes("""
[
 {"nodeId":"1","role":{"type":"role","value":"RootWebArea"},"name":{"type":"computedString","value":"Page"},"childIds":["2"]},
 {"nodeId":"2","role":{"type":"role","value":"button"},"name":{"type":"computedString","value":"Save"},"childIds":[]}
]
""");
        var root = AccessibilityInspector.BuildTree(doc.RootElement);
        Assert.IsNotNull(root);
        Assert.AreEqual("RootWebArea", root.Role);
        Assert.AreEqual(1, root.Children.Count);

        var button = root.Find("button", "Save");
        Assert.IsNotNull(button);
        Assert.AreEqual("button", button.Role);
    }

    [TestMethod]
    public void Find_MatchesOnRoleOnlyWhenNameIsOmitted()
    {
        using var doc = Nodes("""
[
 {"nodeId":"1","role":{"value":"list"},"name":{"value":""},"childIds":["2","3"]},
 {"nodeId":"2","role":{"value":"link"},"name":{"value":"Home"},"childIds":[]},
 {"nodeId":"3","role":{"value":"link"},"name":{"value":"Docs"},"childIds":[]}
]
""");
        var root = AccessibilityInspector.BuildTree(doc.RootElement)!;
        Assert.AreEqual("Home", root.Find("link")!.Name);
        Assert.AreEqual("Docs", root.Find("link", "Docs")!.Name);
        Assert.IsNull(root.Find("link", "Missing"));
    }

    [TestMethod]
    public void Ignored_NodesAreSkippedByFind()
    {
        using var doc = Nodes("""
[
 {"nodeId":"1","role":{"value":"main"},"name":{"value":""},"childIds":["2"]},
 {"nodeId":"2","ignored":true,"role":{"value":"button"},"name":{"value":"Hidden"},"childIds":[]}
]
""");
        var root = AccessibilityInspector.BuildTree(doc.RootElement)!;
        Assert.IsNull(root.Find("button", "Hidden"));
    }

    [TestMethod]
    public void Cycles_InChildIds_DoNotLoopForever()
    {
        using var doc = Nodes("""
[
 {"nodeId":"1","role":{"value":"group"},"name":{"value":""},"childIds":["2"]},
 {"nodeId":"2","role":{"value":"group"},"name":{"value":""},"childIds":["1"]}
]
""");
        var root = AccessibilityInspector.BuildTree(doc.RootElement);
        Assert.IsNotNull(root);
        Assert.AreEqual(1, root.Children.Count);
        Assert.AreEqual(0, root.Children[0].Children.Count, "the back-edge is dropped");
    }

    [TestMethod]
    public void EmptyNodeList_ProducesNoTree()
    {
        using var doc = Nodes("[]");
        Assert.IsNull(AccessibilityInspector.BuildTree(doc.RootElement));
    }
}

[TestClass]
public class WebAuthnModelTests
{
    [TestMethod]
    public void Options_DefaultToPasskeySupport()
    {
        var options = new VirtualAuthenticatorOptions();
        Assert.AreEqual("ctap2", options.Protocol);
        Assert.AreEqual("internal", options.Transport);
        Assert.IsTrue(options.HasResidentKey);
        Assert.IsTrue(options.IsUserVerified);
    }

    [TestMethod]
    public void Credential_SerializesWithProtocolFieldNames()
    {
        var credential = new VirtualCredential
        {
            CredentialId = "AQID",
            RpId = "localhost",
            PrivateKey = "cGs=",
            IsResidentCredential = true,
            SignCount = 3,
        };
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(credential, Json.Options));
        Assert.AreEqual("AQID", doc.RootElement.GetProperty("credentialId").GetString());
        Assert.AreEqual("localhost", doc.RootElement.GetProperty("rpId").GetString());
        Assert.IsTrue(doc.RootElement.GetProperty("isResidentCredential").GetBoolean());
        Assert.AreEqual(3, doc.RootElement.GetProperty("signCount").GetInt32());
        Assert.IsFalse(doc.RootElement.TryGetProperty("userHandle", out _));
    }

    [TestMethod]
    public void Credential_DeserializesFromProtocolReply()
    {
        var credentials = JsonSerializer.Deserialize<List<VirtualCredential>>(
            """[{"credentialId":"AQID","isResidentCredential":true,"rpId":"example.test","privateKey":"cGs=","signCount":1}]""",
            Json.Options)!;
        Assert.AreEqual("example.test", credentials[0].RpId);
        Assert.AreEqual(1, credentials[0].SignCount);
    }

    [TestMethod]
    public void Pkcs8Key_RoundTripsAsBase64()
    {
        // A real P-256 key is what the authenticator expects; this checks the encoding used by the helpers.
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var base64 = Convert.ToBase64String(ecdsa.ExportPkcs8PrivateKey());
        Assert.IsTrue(Convert.FromBase64String(base64).Length > 0);
    }
}

[TestClass]
public class TracingModelTests
{
    [TestMethod]
    public void DefaultCategories_IncludeTimelineAndScriptExecution()
    {
        var categories = new TracingOptions().Categories;
        CollectionAssert.Contains(categories.ToList(), "devtools.timeline");
        CollectionAssert.Contains(categories.ToList(), "v8.execute");
    }
}

[TestClass]
public class TouchscreenArgumentTests
{
    [TestMethod]
    public void Scale_MustBePositive()
    {
        var touchscreen = (Touchscreen)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Touchscreen));
        Assert.Throws<ArgumentOutOfRangeException>(() => touchscreen.PinchAsync(0, 0, 0));
    }
}
