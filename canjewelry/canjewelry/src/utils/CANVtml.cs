using System.Text.RegularExpressions;
using Vintagestory.API.MathTools;

namespace canjewelry.src.utils
{
    public static class CANVtml
    {
        private static readonly Regex TagRegex = new Regex("<[^>]*>", RegexOptions.Compiled);

        // A null or empty colour leaves the text as it is.
        public static string Color(string text, string hex)
            => string.IsNullOrEmpty(hex) ? text : "<font color=\"" + hex + "\">" + text + "</font>";

        public static string Strip(string text) => text == null ? null : TagRegex.Replace(text, "");

        /// <summary>"#RRGGBB" of a socket tier (1-based) from the config, or null when there are no colours.</summary>
        public static string TierColor(int tier)
        {
            string[] colors = canjewelry.config?.socketTiersColors;
            if (colors == null || colors.Length == 0) return null;
            return "#" + colors[GameMath.Clamp(tier - 1, 0, colors.Length - 1)];
        }
    }
}
