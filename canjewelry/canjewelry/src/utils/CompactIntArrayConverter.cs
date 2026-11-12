using System;
using System.Globalization;
using Newtonsoft.Json;

namespace canjewelry.src.utils
{
    // Socket tier arrays are short (1-4 entries) but the default JSON layout spends a line per
    // number, which is what made items_codes_with_socket_count_and_tiers over a thousand lines
    // long. Written as "3,3,3"; a bare number is a one socket shorthand.
    public class CompactIntArrayConverter : CompactNumberArrayConverter<int>
    {
        protected override string Format(int value) => value.ToString(CultureInfo.InvariantCulture);

        protected override bool TryParse(string text, out int value)
            => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

        protected override int FromToken(object value) => Convert.ToInt32(value, CultureInfo.InvariantCulture);

        protected override bool AcceptsBare(JsonToken token) => token == JsonToken.Integer;

        protected override string WrongTokenMessage(JsonToken token)
            => string.Format("[canjewelry] socket tiers must be \"3,3,3\" or [3,3,3], got {0}", token);

        protected override string BadPartMessage(string raw, string part)
            => string.Format("[canjewelry] socket tiers \"{0}\" contain a non integer part \"{1}\"", raw, part);
    }
}
