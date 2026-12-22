using Expandroid.Models;

namespace Expandroid.Tests;

/// <summary>
/// Conversions between espanso (strftime) date formats and the .NET formats the app stores.
/// </summary>
[TestClass]
public sealed class DateFormatTests
{
    [TestMethod]
    [DataRow("%Y-%m-%d", "yyyy-MM-dd")]
    [DataRow("%d/%m/%Y", "dd/MM/yyyy")]
    [DataRow("%H:%M:%S", "HH:mm:ss")]
    [DataRow("%e %b %Y", "d MMM yyyy")]
    [DataRow("%A, %B %d", "dddd, MMMM dd")]
    [DataRow("%I:%M %p", "hh:mm tt")]
    [DataRow("%D", "MM/dd/yyyy")]
    [DataRow("%T", "HH:mm:ss")]
    public void Import_ConvertsStrftimeToDotNet(string espanso, string expected)
    {
        Assert.AreEqual(expected, Utils.GetTheRealFormat(espanso));
    }

    [TestMethod]
    [DataRow("dd/MM/yyyy", "%d/%m/%Y")]
    [DataRow("yyyy-MM-dd", "%Y-%m-%d")]
    [DataRow("MM/dd/yyyy", "%m/%d/%Y")]
    [DataRow("HH:mm", "%H:%M")]
    [DataRow("d MMM yyyy", "%e %b %Y")]
    [DataRow("dddd, MMMM dd", "%A, %B %d")]
    [DataRow("hh:mm:ss tt", "%I:%M:%S %p")]
    public void Export_ConvertsDotNetToStrftime_Issue50(string dotnet, string expected)
    {
        Assert.AreEqual(expected, Utils.ToEspansoFormat(dotnet));
    }

    [TestMethod]
    [DataRow("dd/MM/yyyy")]
    [DataRow("yyyy-MM-dd")]
    [DataRow("dd/MM/%y")]                // from examples/config.yml
    [DataRow("ddHHmmMMMyy")]             // from issue #27
    [DataRow("d MMM yyyy 'at' HH:mm")]   // quoted literal
    [DataRow("dddd, MMMM d")]
    [DataRow("%x")]                      // locale token (issue #63)
    [DataRow("M/d")]                     // tokens with no strftime twin stay as-is
    public void ExportThenImport_GivesBackTheSameFormat_Issue50(string stored)
    {
        string exported = Utils.ToEspansoFormat(stored);
        Assert.AreEqual(stored, Utils.GetTheRealFormat(exported), $"exported as '{exported}'");
    }

    [TestMethod]
    public void LegacyExportConverter_CorruptsDays_Issue50()
    {
        // Documents the bug behind the '%Y-%m-%%e' format reported in #50.
        // GetOriginalFormat is no longer used by the export button.
        Assert.AreEqual("%%e/%m/%Y", Utils.GetOriginalFormat("dd/MM/yyyy"));
    }

    [TestMethod]
    public void Export_HandlesNullAndEmpty()
    {
        Assert.IsNull(Utils.ToEspansoFormat(null));
        Assert.AreEqual("", Utils.ToEspansoFormat(""));
    }
}
