using System;
using System.Text;
using System.Text.Json;
using System.Text.Unicode;

namespace Chatter.MessageBrokers
{
    public class JsonBodyConverter : IBrokeredMessageBodyConverter
    {
        public string ContentType => "application/json";

        public TBody Convert<TBody>(byte[] body)
        {
            ArgumentNullException.ThrowIfNull(body);

            return Utf8.IsValid(body)
                ? JsonSerializer.Deserialize(body.AsSpan(), ChatterJson.TypeInfo<TBody>())
                : JsonSerializer.Deserialize(Stringify(body), ChatterJson.TypeInfo<TBody>());
        }

        public byte[] Convert(object body)
            => GetBytes(Stringify(body));

        public string Stringify(byte[] body)
            => Encoding.UTF8.GetString(body);

        public string Stringify(object body)
            => body is null
                ? "null"
                : JsonSerializer.Serialize(body, ChatterJson.TypeInfo(body.GetType()));

        public byte[] GetBytes(string body)
            => Encoding.UTF8.GetBytes(body);
    }
}
