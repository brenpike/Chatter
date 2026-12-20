using Chatter.Aot.Smoke.Tests.Fakes;
using Chatter.MessageBrokers;
using Chatter.MessageBrokers.AzureServiceBus.Options;
using Chatter.MessageBrokers.Configuration;
using Chatter.MessageBrokers.Receiving;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Chatter.Aot.Smoke.Tests;

public class ConfigurationBindingAotTests
{
    [Fact]
    public void OptionsBuilders_UnderNativeAot_BindInternalAndPublicSettersFromConfiguration()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Chatter:MessageBrokers:TransactionMode"] = nameof(TransactionMode.FullAtomicityViaInfrastructure),
            ["Chatter:MessageBrokers:Recovery:MaxRetryAttempts"] = "7",
            ["Chatter:MessageBrokers:Recovery:CircuitBreaker:NumberOfFailuresBeforeOpen"] = "9",
            ["Chatter:MessageBrokers:Reliability:OutboxProcessingIntervalInMilliseconds"] = "1234",
            ["Chatter:Infrastructure:AzureServiceBus:ConnectionString"] = "Endpoint=sb://aot-smoke-unused.servicebus.windows.net/;SharedAccessKeyName=unused;SharedAccessKey=unused",
            ["Chatter:Infrastructure:AzureServiceBus:MaxConcurrentCalls"] = "11",
            ["Chatter:Infrastructure:AzureServiceBus:SessionIdleTimeout"] = "00:00:42",
            ["Chatter:Infrastructure:AzureServiceBus:RetryPolicy:MaximumRetryCount"] = "4",
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddChatterCqrsWithExplicitHandlers(configuration)
            .AddMessageBrokersWithExplicitReceivers()
            .WithAotJsonSerialization(PingJsonContext.Default)
            .AddAzureServiceBus(asb => asb.UseConfig());

        using var provider = services.BuildServiceProvider();
        var brokerOptions = provider.GetRequiredService<MessageBrokerOptions>();
        var serviceBusOptions = provider.GetRequiredService<ServiceBusOptions>();

        Assert.Equal(TransactionMode.FullAtomicityViaInfrastructure, brokerOptions.TransactionMode);
        Assert.Equal(7, brokerOptions.Recovery.MaxRetryAttempts);
        Assert.Equal(9, brokerOptions.Recovery.CircuitBreakerOptions.NumberOfFailuresBeforeOpen);
        Assert.Equal(1234, brokerOptions.Reliability.OutboxProcessingIntervalInMilliseconds);
        Assert.Equal(11, serviceBusOptions.MaxConcurrentCalls);
        Assert.Equal(TimeSpan.FromSeconds(42), serviceBusOptions.SessionIdleTimeout);
        Assert.Equal(4, serviceBusOptions.RetryOptions.MaxRetries);
    }
}
