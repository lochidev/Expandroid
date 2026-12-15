using Expandroid.Models;

namespace Expandroid.Tests;

/// <summary>
/// Locale-aware date expansion (issues #27 and #63). Uses fixed dates so results never depend on the clock.
/// </summary>
[TestClass]
public sealed class DateLocaleTests
{
    private static readonly DateTime When = new(2024, 8, 10, 15, 49, 0);

    [TestMethod]
    public void GermanLocale_AbbreviatedMonthHasDot_ExplainsIssue27()
    {
        // The reporter in #27 got "101549Aug.24" on a German phone.
        Assert.AreEqual("101549Aug.24", Utils.FormatDate(When, "ddHHmmMMMyy", "de-DE"));
    }

    [TestMethod]
    public void EnglishLocale_FixesIssue27()
    {
        Assert.AreEqual("101549Aug24", Utils.FormatDate(When, "ddHHmmMMMyy", "en-US"));
    }

    [TestMethod]
    [DataRow("en-US", "8/10/2024")]
    [DataRow("de-DE", "10.08.2024")]
    [DataRow("en_GB", "10/08/2024")]   // espanso-style underscore is accepted
    [DataRow("ja-JP", "2024/08/10")]
    public void LocaleShortDate_Issue63(string locale, string expected)
    {
        Assert.AreEqual(expected, Utils.FormatDate(When, "%x", locale));
    }

    [TestMethod]
    public void LocaleTokensMixWithOtherText()
    {
        Assert.AreEqual("on 10.08.2024", Utils.FormatDate(When, "'on' %x", "de-DE"));
    }

    [TestMethod]
    public void HasLocaleTokens()
    {
        Assert.IsTrue(Utils.HasLocaleTokens("%x"));
        Assert.IsTrue(Utils.HasLocaleTokens("dd %X"));
        Assert.IsFalse(Utils.HasLocaleTokens("dd/MM/yyyy"));
        Assert.IsFalse(Utils.HasLocaleTokens(null));
    }

    [TestMethod]
    public void EmptyLocale_UsesCurrentCulture()
    {
        Assert.AreSame(System.Globalization.CultureInfo.CurrentCulture, Utils.GetCulture(""));
        Assert.AreSame(System.Globalization.CultureInfo.CurrentCulture, Utils.GetCulture(null));
    }

    [TestMethod]
    public void UnknownLocale_DoesNotThrow()
    {
        Assert.IsNotNull(Utils.GetCulture("not a locale !!"));
    }
}
