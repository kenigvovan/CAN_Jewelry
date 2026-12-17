using System;
using System.Globalization;
using Newtonsoft.Json;

namespace canjewelry.src.utils
{
    // The buff value ranges: a two element range costs four lines as a JSON array and one as
    // "0.01,0.03". A bare number means a fixed value rather than a range.
    public class CompactFloatArrayConverter : CompactNumberArrayConverter<float>
    {
        // "R" keeps the value exact through the round trip.
        protected override string Format(float value) => value.ToString("R", CultureInfo.InvariantCulture);

        protected override bool TryParse(string text, out float value)
            => float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);

        protected override float FromToken(object value) => Convert.ToSingle(value, CultureInfo.InvariantCulture);

        protected override bool AcceptsBare(JsonToken token) => token == JsonToken.Float || token == JsonToken.Integer;

        protected override string WrongTokenMessage(JsonToken token)
            => string.Format("[canjewelry] a value range must be \"0.01,0.03\" or [0.01, 0.03], got {0}", token);

        protected override string BadPartMessage(string raw, string part)
            => string.Format("[canjewelry] value range \"{0}\" contains a non numeric part \"{1}\"", raw, part);
    }
}
