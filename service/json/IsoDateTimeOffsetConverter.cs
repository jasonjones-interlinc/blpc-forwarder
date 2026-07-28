using Newtonsoft.Json;
using System;

namespace SurePay.BarbadosLightAndPower.Forwarder.service.json
{
    /// <summary>
    /// Serializes DateTimeOffset as "yyyy-MM-ddTHH:mm:sszzz" (e.g. 2025-06-07T12:01:00-04:00),
    /// matching the example in the BLPC RTP API form. Newtonsoft's default "o"/ISO format
    /// would add fractional seconds (e.g. .0000000), which the example does not show.
    /// </summary>
    public class IsoDateTimeOffsetConverter : JsonConverter
    {
        private const string Format = "yyyy-MM-ddTHH:mm:sszzz";

        public override bool CanConvert( Type objectType )
        {
            return objectType == typeof(DateTimeOffset) || objectType == typeof(DateTimeOffset?);
        }

        public override void WriteJson( JsonWriter writer, object value, JsonSerializer serializer )
        {
            if (value == null)
            {
                writer.WriteNull();
                return;
            }

            writer.WriteValue(((DateTimeOffset)value).ToString(Format));
        }

        public override object ReadJson( JsonReader reader, Type objectType, object existingValue, JsonSerializer serializer )
        {
            if (reader.TokenType == JsonToken.Null)
                return null;

            return DateTimeOffset.Parse(reader.Value.ToString());
        }
    }
}