namespace Expandroid.Models
{
    public static class Utils
    {
        public static string GetTheRealFormat(string format)
        {
            format = format.Replace("%Y", "yyyy");
            format = format.Replace("%m", "MM");
            format = format.Replace("%b", "MMM");
            format = format.Replace("%B", "MMMM");
            format = format.Replace("%h", "MMM");
            format = format.Replace("%d", "dd");
            format = format.Replace("%e", "d");
            format = format.Replace("%a", "ddd");
            format = format.Replace("%A", "dddd");
            format = format.Replace("%j", DateTime.Now.DayOfYear.ToString());
            format = format.Replace("%w", DateTime.Now.DayOfWeek.ToString());
            format = format.Replace("%u", (DateTime.Now.DayOfWeek + 1).ToString());
            format = format.Replace("%D", "MM/dd/yyyy");
            format = format.Replace("%F", "yyyy/MM/dd");
            format = format.Replace("%H", "HH");
            format = format.Replace("%I", "hh");
            format = format.Replace("%p", "tt");
            format = format.Replace("%M", "mm");
            format = format.Replace("%S", "ss");
            format = format.Replace("%R", "HH:mm");
            format = format.Replace("%T", "HH:mm:ss");
            format = format.Replace("%r", "hh:mm:ss tt");
            return format;
        }
        // Issues #27 / #63: resolve an espanso "locale" (en-US or en_US) to a culture.
        // Unknown or empty values fall back to the phone's own settings.
        public static System.Globalization.CultureInfo GetCulture(string locale)
        {
            if (string.IsNullOrWhiteSpace(locale))
            {
                return System.Globalization.CultureInfo.CurrentCulture;
            }
            try
            {
                return System.Globalization.CultureInfo.GetCultureInfo(locale.Trim().Replace('_', '-'));
            }
            catch (System.Globalization.CultureNotFoundException)
            {
                return System.Globalization.CultureInfo.CurrentCulture;
            }
        }

        // Issue #63: "%x" = the locale's short date, "%X" = the locale's time (strftime meaning).
        // They are kept as-is in the stored format and only resolved when expanding, so exports
        // stay portable and the result follows the phone's (or the rule's) locale.
        public static bool HasLocaleTokens(string format)
        {
            return format is not null && (format.Contains("%x") || format.Contains("%X"));
        }
        public static string ExpandLocaleTokens(string format, System.Globalization.CultureInfo culture)
        {
            if (format is null)
            {
                return format;
            }
            return format
                .Replace("%x", culture.DateTimeFormat.ShortDatePattern)
                .Replace("%X", culture.DateTimeFormat.LongTimePattern);
        }
        // Formats a date variable the way the service does, honouring Locale and %x / %X.
        public static string FormatDate(DateTime when, string format, string locale)
        {
            System.Globalization.CultureInfo culture = GetCulture(locale);
            return when.ToString(ExpandLocaleTokens(format, culture), culture);
        }
        // Issue #50: converts a stored .NET date format back to espanso/strftime for export.
        // Unlike GetOriginalFormat (kept for reference) it scans left to right and matches the
        // longest token first, so "dd" never becomes "%%e" and "MMM" never becomes "%mM".
        // Only tokens that GetTheRealFormat maps back are converted; anything else (quoted
        // text, separators, "%y", single "M", ...) is copied unchanged, so an export followed by
        // an import gives back exactly the same format.
        private static readonly (string Net, string Strftime)[] _exportTokens =
        [
            ("yyyy", "%Y"), ("MMMM", "%B"), ("MMM", "%b"), ("MM", "%m"),
            ("dddd", "%A"), ("ddd", "%a"), ("dd", "%d"), ("d", "%e"),
            ("HH", "%H"), ("hh", "%I"), ("mm", "%M"), ("ss", "%S"), ("tt", "%p"),
        ];
        public static string ToEspansoFormat(string format)
        {
            if (string.IsNullOrEmpty(format))
            {
                return format;
            }
            var sb = new System.Text.StringBuilder(format.Length + 8);
            int i = 0;
            while (i < format.Length)
            {
                char c = format[i];
                // already strftime ("%y", "%x", ...) or an escaped char: copy both chars
                if ((c == '%' || c == '\\') && i + 1 < format.Length)
                {
                    sb.Append(format, i, 2);
                    i += 2;
                    continue;
                }
                // quoted literal: copy through the closing quote
                if (c == '\'' || c == '"')
                {
                    int end = format.IndexOf(c, i + 1);
                    end = end == -1 ? format.Length - 1 : end;
                    sb.Append(format, i, end - i + 1);
                    i = end + 1;
                    continue;
                }
                // a whole run of one letter (e.g. "MMM") is a single .NET token
                int run = 1;
                while (i + run < format.Length && format[i + run] == c)
                {
                    run++;
                }
                string token = format.Substring(i, run);
                string mapped = null;
                foreach ((string net, string strftime) in _exportTokens)
                {
                    if (net == token)
                    {
                        mapped = strftime;
                        break;
                    }
                }
                sb.Append(mapped ?? token);
                i += run;
            }
            return sb.ToString();
        }

        public static string GetOriginalFormat(string format)
        {
            format = format.Replace("yyyy", "%Y");
            format = format.Replace("MM", "%m");
            format = format.Replace("MMM", "%b");
            format = format.Replace("MMMM", "%B");
            format = format.Replace("dd", "%d");
            format = format.Replace("d", "%e");
            format = format.Replace("ddd", "%a");
            format = format.Replace("dddd", "%A");
            format = format.Replace("MM/dd/yyyy", "%D");
            format = format.Replace("yyyy/MM/dd", "%F");
            format = format.Replace("HH", "%H");
            format = format.Replace("hh", "%I");
            format = format.Replace("tt", "%p");
            format = format.Replace("mm", "%M");
            format = format.Replace("ss", "%S");
            format = format.Replace("HH:mm", "%R");
            format = format.Replace("HH:mm:ss", "%T");
            format = format.Replace("hh:mm:ss tt", "%r");
            return format;
        }
    }
}
