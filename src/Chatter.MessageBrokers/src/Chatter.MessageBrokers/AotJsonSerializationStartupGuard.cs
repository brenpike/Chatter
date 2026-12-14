using Microsoft.Extensions.Hosting;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Chatter.MessageBrokers
{
    /// <summary>
    /// Refuses to start a host that runs without reflection-based serialization and never added a source-generated
    /// <see cref="System.Text.Json.Serialization.JsonSerializerContext"/> through <c>WithAotJsonSerialization</c>.
    /// </summary>
    internal sealed class AotJsonSerializationStartupGuard : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken)
            => ChatterJson.HasConsumerTypeInfoResolver
                ? Task.CompletedTask
                : throw new InvalidOperationException("Reflection-based JSON serialization is disabled, as it is under Native AOT, and no source-generated JsonSerializerContext was added. Call WithAotJsonSerialization with a context that declares every message body type.");

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
