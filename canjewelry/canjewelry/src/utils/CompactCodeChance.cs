using System;
using System.Globalization;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace canjewelry.src.utils
{
    /// <summary>The "code chance" short form shared by the gem drop and panning drop converters.</summary>
    internal static class CompactCodeChance
    {
        public const char SEPARATOR = ' ';

        /// <summary>A code with whitespace in it could not be split back apart.</summary>
        public static bool CanWrite(string code) => code.IndexOf(SEPARATOR) < 0;

        public static string Format(string code, string chance) => code + SEPARATOR + chance;

        /// <param name="what">"gem drop" or "panning drop", for the error messages</param>
        /// <param name="example">a valid entry, for the error messages</param>
        public static void Parse(string raw, string what, string example, out string code, out float chance)
        {
            string text = raw?.Trim();
            if (string.IsNullOrEmpty(text)) throw new JsonException("[canjewelry] empty " + what + " entry");

            int split = text.LastIndexOf(SEPARATOR);
            if (split <= 0 || split == text.Length - 1)
            {
                throw new JsonException(string.Format(
                    "[canjewelry] {0} \"{1}\" is not in the \"code chance\" form, e.g. \"{2}\"", what, raw, example));
            }

            code = text.Substring(0, split).TrimEnd();
            string chanceText = text.Substring(split + 1).TrimStart();
            if (!float.TryParse(chanceText, NumberStyles.Float, CultureInfo.InvariantCulture, out chance))
            {
                throw new JsonException(string.Format(
                    "[canjewelry] {0} \"{1}\" has an unparseable chance \"{2}\"", what, raw, chanceText));
            }
        }

        /// <summary>Case-insensitive property lookup.</summary>
        public static JToken CI(JObject o, string key) => o.GetValue(key, StringComparison.OrdinalIgnoreCase);
    }
}
