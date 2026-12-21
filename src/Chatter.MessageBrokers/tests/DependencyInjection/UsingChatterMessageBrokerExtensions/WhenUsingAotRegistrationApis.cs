using Chatter.CQRS;
using Chatter.CQRS.DependencyInjection;
using Chatter.MessageBrokers.Receiving;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System;
using System.Linq;
using System.Reflection;
using System.Text.Json.Serialization;
using Xunit;

namespace Chatter.MessageBrokers.Tests.DependencyInjection.UsingChatterMessageBrokerExtensions
{
    // The AOT-facing registration APIs, exercised under the JIT.
    public partial class WhenUsingAotRegistrationApis
    {
        private static readonly Assembly NoBrokeredMessageAssembly = typeof(IMessage).Assembly;

        private static IChatterBuilder NewBuilder(ServiceCollection services)
            => services.AddChatterCqrs(new ConfigurationBuilder().Build(), NoBrokeredMessageAssembly);

        private static string[] Describe(ServiceCollection services)
            => services.Select(d => $"{d.Lifetime} {d.ServiceType} {d.ImplementationType} {d.ImplementationInstance?.GetType()} {d.ImplementationFactory is not null}").ToArray();

        [Fact]
        public void ExplicitReceiversMustRegisterTheSameCoreServicesAsTheScanningOverload()
        {
            var scanned = new ServiceCollection();
            NewBuilder(scanned).AddMessageBrokers(receiverHandlerSourceBuilder: b => b.WithExplicitAssemblies(NoBrokeredMessageAssembly));

            var explicitReceivers = new ServiceCollection();
            NewBuilder(explicitReceivers).AddMessageBrokersWithExplicitReceivers();

            Describe(explicitReceivers).Should().Equal(Describe(scanned));
        }

        public class PrivateSetterDto
        {
            public string Name { get; private set; }
        }

        [JsonSerializable(typeof(PrivateSetterDto))]
        private partial class PrivateSetterDtoJsonContext : JsonSerializerContext
        {
        }

        [Fact]
        public void AotJsonSerializationMustNotChangeReflectionSerialization()
        {
            const string json = "{\"Name\":\"a-name\"}";
            var before = ChatterJson.Deserialize<PrivateSetterDto>(json);

            NewBuilder(new ServiceCollection()).WithAotJsonSerialization(PrivateSetterDtoJsonContext.Default);

            ChatterJson.HasConsumerTypeInfoResolver.Should().BeTrue();
            var after = ChatterJson.Deserialize<PrivateSetterDto>(json);
            after.Name.Should().Be("a-name", "the JIT keeps the reflection option set, which populates private setters");
            ChatterJson.Serialize(after).Should().Be(ChatterJson.Serialize(before));
        }

        public class ExplicitReceiverMessage : IMessage
        {
        }

        [Fact]
        public void AddReceiverWithOptionsMustRegisterTheReceiverAndHostedServiceWithThatInstance()
        {
            var options = new ReceiverOptions { MessageReceiverPath = "explicit-path" };
            var services = new ServiceCollection();

            services.AddReceiver<ExplicitReceiverMessage>(options);

            services.Should().ContainSingle(d => d.ServiceType == typeof(IBrokeredMessageReceiver<ExplicitReceiverMessage>)
                                                 && d.ImplementationType == typeof(BrokeredMessageReceiver<ExplicitReceiverMessage>)
                                                 && d.Lifetime == ServiceLifetime.Scoped);

            using var provider = services.BuildServiceProvider();
            provider.GetRequiredService<IDiscoveredReceiverRegistry>().DiscoveredReceivers.Should().ContainSingle().Which.Should().BeSameAs(options);

            var hosted = provider.GetServices<IHostedService>().Should().ContainSingle().Which;
            hosted.Should().BeOfType<BrokeredMessageReceiverBackgroundService<ExplicitReceiverMessage>>();
            hosted.GetType().GetField("_options", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(hosted).Should().BeSameAs(options);
        }
    }
}
