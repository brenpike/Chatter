using System;
using System.Buffers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Chatter.MessageBrokers
{
    /// <summary>
    /// Global enum <see cref="JsonConverter{T}"/> restoring Newtonsoft read-leniency parity for enum DTO
    /// properties: Newtonsoft's default <c>JsonConvert.DeserializeObject</c> accepted BOTH the enum NAME
    /// (e.g. <c>{"Status":"Booked"}</c>) and its numeric value on read, whereas System.Text.Json's shared
    /// <see cref="ChatterJson.Options"/> (no enum converter) reads numbers ONLY and throws
    /// <see cref="JsonException"/> on a name. This converter accepts names (case-insensitively, matching
    /// Newtonsoft) AND numbers on READ, while WRITING the numeric value so the wire output stays byte-identical
    /// to both the prior Newtonsoft serialization and the pre-converter STJ output (Newtonsoft's default and
    /// STJ's default both write enums as numbers). Golden byte-parity is therefore preserved.
    /// </summary>
    /// <remarks>
    /// READ-leniency-only by construction: the <see cref="JsonConverter{T}.Write"/> path emits the numeric
    /// value via <see cref="Utf8JsonWriter.WriteNumberValue(long)"/> (signed) / <c>WriteNumberValue(ulong)</c>
    /// (for <c>ulong</c>-backed enums), never the name, so no <c>WriteAsString</c>-style wire change is
    /// introduced. For a nullable enum member STJ passes <c>Nullable&lt;TEnum&gt;</c> as <c>typeToConvert</c>, so
    /// <see cref="Read"/> unwraps it to the underlying enum type before parsing.
    /// Typed <c>object</c> rather than one closed converter per enum, so no enum type is ever constructed with
    /// <c>MakeGenericType</c>, which Native AOT cannot do.
    /// </remarks>
    internal sealed class NumericWriteStringReadEnumConverter : JsonConverter<object>
    {
        public override bool CanConvert(Type typeToConvert) => typeToConvert.IsEnum;

        public override object Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            typeToConvert = Nullable.GetUnderlyingType(typeToConvert) ?? typeToConvert;
            switch (reader.TokenType)
            {
                case JsonTokenType.String:
                    // Newtonsoft parsed enum names case-insensitively (and tolerated comma-separated
                    // [Flags] combinations). Enum.TryParse(ignoreCase: true) restores both behaviors.
                    var name = reader.GetString();
                    if (Enum.TryParse(typeToConvert, name, ignoreCase: true, out var parsed))
                    {
                        return parsed;
                    }

                    throw new JsonException(
                        $"The JSON value '{name}' could not be converted to {typeToConvert}.");

                case JsonTokenType.Number:
                    // STJ's own numeric read path. Route through the underlying integral type so values
                    // outside the int range (long/ulong-backed enums) round-trip.
                    return ReadNumber(ref reader, typeToConvert);

                default:
                    throw new JsonException(
                        $"Unexpected token {reader.TokenType} when reading enum {typeToConvert}.");
            }
        }

        public override void Write(Utf8JsonWriter writer, object value, JsonSerializerOptions options)
        {
            // Write the NUMERIC value to preserve Newtonsoft/STJ default numeric wire parity.
            if (Enum.GetUnderlyingType(value.GetType()) == typeof(ulong))
            {
                writer.WriteNumberValue(Convert.ToUInt64(value));
            }
            else
            {
                writer.WriteNumberValue(Convert.ToInt64(value));
            }
        }

        private static object ReadNumber(ref Utf8JsonReader reader, Type enumType)
        {
            if (Enum.GetUnderlyingType(enumType) == typeof(ulong))
            {
                if (!reader.TryGetUInt64(out var unsignedValue))
                {
                    throw new JsonException(
                        $"The JSON value '{ReadRawNumberText(ref reader)}' could not be converted to {enumType}.");
                }

                return Enum.ToObject(enumType, unsignedValue);
            }

            if (!reader.TryGetInt64(out var signedValue))
            {
                throw new JsonException(
                    $"The JSON value '{ReadRawNumberText(ref reader)}' could not be converted to {enumType}.");
            }

            return Enum.ToObject(enumType, signedValue);
        }

        // The raw text of the current number token, so a numeric value with no integral representation
        // is named in the failure the way an unparseable enum name is.
        private static string ReadRawNumberText(ref Utf8JsonReader reader)
            => reader.HasValueSequence
                ? Encoding.UTF8.GetString(reader.ValueSequence.ToArray())
                : Encoding.UTF8.GetString(reader.ValueSpan);
    }
}
