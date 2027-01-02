namespace TNagy.Webwright.Tests.Unit;

[TestClass]
public class SubresourceIntegrityLogicTests
{
    private const string Site = "shop.example";
    private const string Hash = "sha384-oqVuAfXRKap7fdgcCY5uykM6+R9GqQ8K/uxy9rx7HNQlGYl1kPzQho1wx4JwY8wC";

    private static SubresourceElement Script(string url, string? integrity = null, string? crossOrigin = null) =>
        new("script", url, integrity, crossOrigin);

    private static SubresourceIntegrityRule[] Rules(SubresourceIntegrityReport report) => report.Violations.Select(v => v.Rule).ToArray();

    [TestMethod]
    public void ThirdPartyScriptWithoutIntegrity_IsFlagged()
    {
        var report = SubresourceIntegrityAudit.Evaluate([Script("https://cdn.example.net/lib.js")], Site);

        CollectionAssert.AreEqual(new[] { SubresourceIntegrityRule.MissingIntegrity }, Rules(report));
    }

    [TestMethod]
    public void FirstPartyFiles_AreNotChecked_UnlessAskedFor()
    {
        var elements = new[] { Script("https://shop.example/app.js") };

        Assert.IsTrue(SubresourceIntegrityAudit.Evaluate(elements, Site).Passed);
        Assert.IsFalse(SubresourceIntegrityAudit.Evaluate(elements, Site, includeFirstParty: true).Passed);
    }

    [TestMethod]
    public void ValidHashWithCrossorigin_Passes()
    {
        var report = SubresourceIntegrityAudit.Evaluate(
            [Script("https://cdn.example.net/lib.js", Hash, crossOrigin: "anonymous")], Site);

        Assert.IsTrue(report.Passed, report.ToString());
        Assert.AreEqual(1, report.ElementsChecked);
    }

    [TestMethod]
    public void IntegrityWithoutCrossorigin_IsFlagged()
    {
        var report = SubresourceIntegrityAudit.Evaluate([Script("https://cdn.example.net/lib.js", Hash)], Site);

        CollectionAssert.AreEqual(new[] { SubresourceIntegrityRule.IntegrityWithoutCrossorigin }, Rules(report));
    }

    [TestMethod]
    public void WeakOrMalformedHash_IsFlagged_ButAnyValidTokenIsEnough()
    {
        var weak = SubresourceIntegrityAudit.Evaluate([Script("https://cdn.example.net/a.js", "md5-abc", "anonymous")], Site);
        var mixed = SubresourceIntegrityAudit.Evaluate([Script("https://cdn.example.net/b.js", "md5-abc " + Hash, "anonymous")], Site);

        CollectionAssert.AreEqual(new[] { SubresourceIntegrityRule.MalformedIntegrity }, Rules(weak));
        Assert.IsTrue(mixed.Passed, mixed.ToString());
    }

    [TestMethod]
    public void HashToken_RequiresBase64AfterTheAlgorithm()
    {
        Assert.IsTrue(SubresourceIntegrityAudit.HasValidHash("sha256-abc123="));
        Assert.IsFalse(SubresourceIntegrityAudit.HasValidHash("sha256-"));
        Assert.IsFalse(SubresourceIntegrityAudit.HasValidHash("sha1-abc"));
    }
}

[TestClass]
public class StorageContentLogicTests
{
    private static StorageAreaItem Item(string key, string value, string area = "local") => new(area, key, value);

    private static StorageRule[] Rules(StorageAuditReport report) => report.Violations.Select(v => v.Rule).ToArray();

    [TestMethod]
    public void Email_IsFlagged()
    {
        var report = StorageContentAudit.Evaluate([Item("profile", "{\"mail\":\"jane.doe@example.com\"}")]);

        CollectionAssert.Contains(Rules(report), StorageRule.EmailAddress);
    }

    [TestMethod]
    public void PaymentCard_IsFlaggedOnlyWhenLuhnPasses()
    {
        var valid = StorageContentAudit.Evaluate([Item("cart", "card 4111 1111 1111 1111")]);
        var invalid = StorageContentAudit.Evaluate([Item("order", "ref 1234 5678 9012 3456")]);

        CollectionAssert.Contains(Rules(valid), StorageRule.PaymentCardNumber);
        CollectionAssert.DoesNotContain(Rules(invalid), StorageRule.PaymentCardNumber);
    }

    [TestMethod]
    public void JsonWebToken_IsFlagged()
    {
        var report = StorageContentAudit.Evaluate([Item("auth", "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjMifQ.c2lnbmF0dXJl")]);

        CollectionAssert.Contains(Rules(report), StorageRule.JsonWebToken);
    }

    [TestMethod]
    public void SensitiveKeyNames_AreFlagged()
    {
        var report = StorageContentAudit.Evaluate([Item("apiKey", "x", "session"), Item("theme", "dark")]);

        Assert.AreEqual(1, report.Violations.Count(v => v.Rule == StorageRule.SensitiveKeyName));
        Assert.AreEqual("apiKey", report.Violations.Single().Key);
        Assert.AreEqual("session", report.Violations.Single().Area);
    }

    [TestMethod]
    public void LargeValues_AreFlagged_AgainstTheLimit()
    {
        var options = new StorageAuditOptions { MaxValueBytes = 10 };

        var report = StorageContentAudit.Evaluate([Item("blob", new string('x', 11)), Item("small", "ok")], options);

        Assert.AreEqual(1, report.Violations.Count(v => v.Rule == StorageRule.LargeValue));
        Assert.AreEqual(13, report.TotalBytes);
    }

    [TestMethod]
    public void Report_NeverIncludesTheValue()
    {
        const string secret = "jane.doe@example.com";

        var report = StorageContentAudit.Evaluate([Item("profile", secret)]);

        Assert.IsFalse(report.ToString().Contains(secret, StringComparison.Ordinal));
        Assert.IsFalse(report.Violations.Any(v => v.Message.Contains(secret, StringComparison.Ordinal)));
    }

    [TestMethod]
    public void IgnoredKeys_AndDisabledContentChecks_AreLeftOut()
    {
        var entries = new[] { Item("analytics_email", "jane@example.com"), Item("profile", "jane@example.com") };

        var ignored = StorageContentAudit.Evaluate(entries, new StorageAuditOptions { IgnoreKeys = ["analytics_*"] });
        var noContent = StorageContentAudit.Evaluate(entries, new StorageAuditOptions { CheckValueContent = false });

        Assert.AreEqual(1, ignored.Violations.Count);
        Assert.AreEqual(0, noContent.Violations.Count);
        Assert.AreEqual(2, noContent.EntriesChecked);
    }
}
