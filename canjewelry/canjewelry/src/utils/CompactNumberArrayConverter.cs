using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace canjewelry.src.utils
{
    // Writes a number array as "a,b,c" on one line and reads both that and the plain array form,
    // so hand edited configs from older versions keep loading. A bare number reads as one element.
    public abstract class CompactNumberArrayConverter<T> : JsonConverter<T[]>
    {
        private const char SEPARATOR = ',';

        protected abstract string Format(T value);
        protected abstract bool TryParse(string text, out T value);
        protected abstract T FromToken(object value);
        /// <summary>Whether a bare number of this token type is accepted.</summary>
        protected abstract bool AcceptsBare(JsonToken token);
        protected abstract string WrongTokenMessage(JsonToken token);
        protected abstract string BadPartMessage(string raw, string part);

        public override void WriteJson(JsonWriter writer, T[] value, JsonSerializer serializer)
        {
            if (value == null) { writer.WriteNull(); return; }

            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < value.Length; i++)
            {
                if (i > 0) sb.Append(SEPARATOR);
                sb.Append(Format(value[i]));
            }
            writer.WriteValue(sb.ToString());
        }

        public override T[] ReadJson(JsonReader reader, Type objectType, T[] existingValue, bool hasExistingValue, JsonSerializer serializer)
        {
            switch (reader.TokenType)
            {
                case JsonToken.Null:
                    return null;

                case JsonToken.String:
                    return ParseCompact((string)reader.Value);

                case JsonToken.StartArray:
                    var values = new List<T>();
                    while (reader.Read() && reader.TokenType != JsonToken.EndArray)
                    {
                        values.Add(FromToken(reader.Value));
                    }
                    return values.ToArray();

                default:
                    if (AcceptsBare(reader.TokenType)) return new[] { FromToken(reader.Value) };
                    throw new JsonException(WrongTokenMessage(reader.TokenType));
            }
        }

        private T[] ParseCompact(string raw)
        {
            string text = raw?.Trim();
            if (string.IsNullOrEmpty(text)) return new T[0];

            string[] parts = text.Split(SEPARATOR);
            T[] result = new T[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                if (!TryParse(parts[i].Trim(), out result[i]))
                {
                    throw new JsonException(BadPartMessage(raw, parts[i]));
                }
            }
            return result;
        }
    }
}
