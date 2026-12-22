using System.Text.Json.Serialization;
using YamlDotNet.Serialization;

namespace Expandroid.Models
{
    public class DictWrapper
    {
        [JsonPropertyName("globalVars")]
        public List<Var> Global_vars { get; set; }
        [JsonPropertyName("matches")]
        public List<Match> Matches { get; set; }
    }
    public class FormOption
    {
        public bool Multiline { get; set; } = false;
        public string Type { get; set; } // list or choice
        public List<string> Values { get; set; }
    }
    public class Match
    {
        public Match()
        {

        }
        public Match(Match og)
        {
            Trigger = og.Trigger;
            Replace = og.Replace;
            Vars = [.. og.Vars];
            Word = og.Word;
            Form = og.Form;
            Form_Fields = og.Form_Fields;
            Left_Word = og.Left_Word;
            Right_Word = og.Right_Word;
            Enabled = og.Enabled;
        }
        public string Trigger { get; set; }
        public string Replace { get; set; }
        public List<Var> Vars { get; set; }
        //[YamlMember(ScalarStyle = ScalarStyle.Literal)]
        public string Form { get; set; }
        public Dictionary<string, FormOption> Form_Fields { get; set; }
        public bool Word { get; set; } = false;
        // espanso's one-sided boundaries (issue #69). Serialised as left_word / right_word in YAML.
        public bool Left_Word { get; set; } = false;
        public bool Right_Word { get; set; } = false;
        // Issue #62: lets a rule be switched off without deleting it. Kept in the app's JSON
        // (keywords.json and JSON export) but not written to YAML, so .yml exports stay valid
        // espanso configs (espanso has no such field).
        [YamlIgnore]
        public bool Enabled { get; set; } = true;
    }
    public class Var
    {
        public Var() { }
        public Var(Var og)
        {
            Name = og.Name;
            Type = og.Type;
            Params = new(og.Params);
        }
        public string Name { get; set; }
        public string Type { get; set; } // echo, random, clipboard and date only supported
        public Params Params { get; set; }
    }
    public class Params
    {
        public Params() { }
        public Params(Params og)
        {
            Echo = og.Echo;
            Format = og.Format;
            Offset = og.Offset;
            Cmd = og.Cmd;
            Choices = og.Choices;
            Locale = og.Locale;
        }
        public string Echo { get; set; }
        public string Format { get; set; }
        public long Offset { get; set; } = 0;
        public string Cmd { get; set; }
        public string Layout { get; set; }
        public List<string> Choices { get; set; }
        // Issues #27 / #63: espanso's optional "locale" for date variables, e.g. "en-US" or "de-DE".
        // Empty means the phone's language settings.
        public string Locale { get; set; }
    }
}
