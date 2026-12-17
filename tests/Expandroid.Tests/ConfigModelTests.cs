using Expandroid.Models;
using System.Text.Json;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Expandroid.Tests;

/// <summary>
/// YAML / JSON handling of the config model, using the same serializer settings as the app
/// (Index.razor import/export and ConfigImportReceiver).
/// </summary>
[TestClass]
public sealed class ConfigModelTests
{
    private static IDeserializer NewDeserializer() => new DeserializerBuilder()
        .WithNamingConvention(UnderscoredNamingConvention.Instance)
        .IgnoreUnmatchedProperties()
        .Build();

    private static ISerializer NewSerializer() => new SerializerBuilder()
        .WithNamingConvention(UnderscoredNamingConvention.Instance)
        .Build();

    [TestMethod]
    public void ExampleConfig_Parses()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "TestData", "config.yml");
        DictWrapper config = NewDeserializer().Deserialize<DictWrapper>(File.ReadAllText(path));

        Assert.IsNotNull(config.Global_vars);
        Assert.AreEqual("global", config.Global_vars[0].Name);
        Assert.IsTrue(config.Matches.Count >= 10, $"only {config.Matches.Count} matches");

        Match yesterday = config.Matches.Single(m => m.Trigger == ":yesterday");
        Assert.AreEqual(-86400, yesterday.Vars[0].Params.Offset);

        Match bform = config.Matches.Single(m => m.Trigger == ":bform");
        Assert.IsTrue(bform.Form.Contains("[[name]]"));
        Assert.IsTrue(bform.Form_Fields["text"].Multiline);

        Match choice = config.Matches.Single(m => m.Trigger == ":choice");
        Assert.AreEqual("choice", choice.Form_Fields["choices"].Type);
        Assert.AreEqual(2, choice.Form_Fields["choices"].Values.Count);
    }

    [TestMethod]
    public void OneSidedWordBoundaries_ParseFromEspansoYaml_Issue69()
    {
        const string yaml = """
            matches:
              - trigger: mila
                replace: Milano
                left_word: true
              - trigger: tion
                replace: TION
                right_word: true
            """;
        DictWrapper config = NewDeserializer().Deserialize<DictWrapper>(yaml);
        Assert.IsTrue(config.Matches[0].Left_Word);
        Assert.IsFalse(config.Matches[0].Right_Word);
        Assert.IsTrue(config.Matches[1].Right_Word);
        Assert.IsFalse(config.Matches[1].Word);
    }

    [TestMethod]
    public void OneSidedWordBoundaries_ExportWithEspansoNames_Issue69()
    {
        var wrapper = new DictWrapper
        {
            Matches = [new Match { Trigger = "a", Replace = "b", Vars = [], Left_Word = true }],
        };
        string yaml = NewSerializer().Serialize(wrapper);
        StringAssert.Contains(yaml, "left_word: true");
        StringAssert.Contains(yaml, "right_word: false");
    }

    [TestMethod]
    public void Enabled_IsNotWrittenToYaml_Issue62()
    {
        var wrapper = new DictWrapper
        {
            Matches = [new Match { Trigger = "a", Replace = "b", Vars = [], Enabled = false }],
        };
        string yaml = NewSerializer().Serialize(wrapper);
        Assert.IsFalse(yaml.Contains("enabled"), yaml);
    }

    [TestMethod]
    public void Enabled_DefaultsToTrueForOldSaveFiles_Issue62()
    {
        // keywords.json written by older versions has no "Enabled" field.
        const string oldJson = """{"t:omw":{"Trigger":"t:omw","Replace":"On my way","Vars":[],"Word":false}}""";
        var dict = JsonSerializer.Deserialize<Dictionary<string, Match>>(oldJson);
        Assert.IsTrue(dict["t:omw"].Enabled);
    }

    [TestMethod]
    public void Enabled_SurvivesJsonSave_Issue62()
    {
        var dict = new Dictionary<string, Match> { ["x"] = new Match { Trigger = "x", Replace = "y", Vars = [], Enabled = false } };
        var back = JsonSerializer.Deserialize<Dictionary<string, Match>>(JsonSerializer.Serialize(dict));
        Assert.IsFalse(back["x"].Enabled);
    }

    [TestMethod]
    public void Locale_ParsesFromEspansoYaml_Issue63()
    {
        const string yaml = """
            matches:
              - trigger: :d
                replace: "{{d}}"
                vars:
                  - name: d
                    type: date
                    params:
                      format: "%x"
                      locale: de-DE
            """;
        DictWrapper config = NewDeserializer().Deserialize<DictWrapper>(yaml);
        Assert.AreEqual("de-DE", config.Matches[0].Vars[0].Params.Locale);
    }

    [TestMethod]
    public void CopyConstructors_CopyNewFields()
    {
        var original = new Match
        {
            Trigger = "t", Replace = "r", Word = false, Left_Word = true, Right_Word = true, Enabled = false,
            Vars = [new Var { Name = "d", Type = "date", Params = new Params { Format = "%x", Locale = "de-DE" } }],
        };
        var copy = new Match(original);
        Assert.IsTrue(copy.Left_Word);
        Assert.IsTrue(copy.Right_Word);
        Assert.IsFalse(copy.Enabled);

        var varCopy = new Var(original.Vars[0]);
        Assert.AreEqual("de-DE", varCopy.Params.Locale);
        Assert.AreNotSame(original.Vars[0].Params, varCopy.Params);
    }
}
