using Chatter.Aot.Smoke.Tests.Fakes;
using Chatter.MessageBrokers;
using Chatter.MessageBrokers.Context;
using Chatter.MessageBrokers.RabbitMQ;
using Chatter.MessageBrokers.Receiving;
using Chatter.MessageBrokers.Reliability.Outbox;
using Chatter.MessageBrokers.Routing.Options;
using Chatter.MessageBrokers.Routing.Slips;
using Chatter.MessageBrokers.Sending;
using Chatter.MessageBrokers.SqlServiceBroker;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Chatter.Aot.Smoke.Tests;

public class SerializationAotTests
{
    [Fact]
    public void ReflectionSerialization_IsOff_UnderNativeAot()
    {
        Assert.False(RuntimeFeature.IsDynamicCodeSupported);
        Assert.False(JsonSerializer.IsReflectionEnabledByDefault);
    }

    [Fact]
    public void BodyConverters_RoundTripADeclaredBody()
    {
        var body = new PingPublicDto { Name = "ping", Status = PingResultStatus.Closed };

        foreach (IBrokeredMessageBodyConverter converter in new IBrokeredMessageBodyConverter[] { new JsonBodyConverter(), new RabbitMqBodyConverter(), new JsonUnicodeBodyConverter() })
        {
            var roundTripped = converter.Convert<PingPublicDto>(converter.Convert(body));

            Assert.Equal("ping", roundTripped.Name);
            Assert.Equal(PingResultStatus.Closed, roundTripped.Status);
        }
    }

    [Fact]
    public void JsonBodyConverter_SerializesTheRuntimeTypeBehindAnObjectReference()
    {
        object body = new PingPublicDto { Name = "runtime" };

        Assert.Contains("\"runtime\"", new JsonBodyConverter().Stringify(body));
    }

    [Fact]
    public void JsonBodyConverter_StringifiesANullBody()
        => Assert.Equal("null", new JsonBodyConverter().Stringify((object)null!));

    [Fact]
    public void JsonBodyConverter_RefusesAnUndeclaredBody()
        => Assert.Throws<NotSupportedException>(() => new JsonBodyConverter().Convert(new PingUndeclaredDto()));

    [Fact]
    public void ChatterJson_ReadsWithTheWireLeniencies()
    {
        var dto = ChatterJson.Deserialize<PingPublicDto>("{\"name\":\"abc\",\"status\":\"closed\"}");

        Assert.Equal("abc", dto.Name);
        Assert.Equal(PingResultStatus.Closed, dto.Status);
        Assert.Equal(PingStatus.Closed, ChatterJson.Deserialize<PingStatus>("\"CLOSED\""));
        Assert.Equal("1", ChatterJson.Serialize(PingStatus.Closed));
    }

    [Fact]
    [Trait("AotStatus", "KnownGap")]
    public void NonPublicSetterOrConstructor_IsNotPopulated_WithoutReflection()
    {
        Assert.Throws<NotSupportedException>(() => ChatterJson.Deserialize<PingPrivateSetterDto>("{\"Name\":\"abc\"}"));
        Assert.Throws<NotSupportedException>(() => ChatterJson.Deserialize<PingPrivateCtorDto>("{\"Name\":\"abc\"}"));
    }

    [Fact]
    public async Task InMemoryOutbox_PersistsAndReplaysTheMessageContextChatterWrites()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddChatterCqrsWithExplicitHandlers(new ConfigurationBuilder().Build())
            .AddMessageBrokersWithExplicitReceivers();
        using var provider = services.BuildServiceProvider();
        var outbox = provider.GetRequiredService<IBrokeredMessageOutbox>();

        var sentAt = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        var timeToLive = TimeSpan.FromMinutes(5);
        var conversationHandle = Guid.NewGuid();
        var messageContext = new Dictionary<string, object>
        {
            [MessageContext.ContentType] = "application/json",
            ["SentAtUtc"] = sentAt,
            [MessageContext.ReceiveAttempts] = 1,
            [MessageContext.TimeToLive] = timeToLive,
            ["ConversationHandle"] = conversationHandle,
            ["DeliveryTag"] = 42UL,
            ["Price"] = 1.5m,
        };
        var outbound = new OutboundBrokeredMessage("aot-outbox-1", "{}"u8.ToArray(), messageContext, "dest", new JsonBodyConverter());

        await outbox.SendToOutbox(outbound, null, TestContext.Current.CancellationToken);
        var pending = (await ((IPollableOutboxStore)outbox).GetUnprocessedMessagesFromOutbox(TestContext.Current.CancellationToken)).Single(m => m.MessageId == "aot-outbox-1");
        var replayed = MessageContext.MaterializePersistedContext(pending.MessageContext);

        Assert.Equal("application/json", replayed[MessageContext.ContentType]);
        Assert.Equal(sentAt, replayed["SentAtUtc"]);
        Assert.Equal(1L, replayed[MessageContext.ReceiveAttempts]);
        Assert.Equal(timeToLive.ToString(), replayed[MessageContext.TimeToLive]);
        Assert.Equal(conversationHandle.ToString(), replayed["ConversationHandle"]);
        Assert.Equal(42UL, Convert.ToUInt64(replayed["DeliveryTag"]));
    }

    [Fact]
    public void RoutingSlip_AttachesAndDetaches()
    {
        var slip = RoutingSlipBuilder.NewRoutingSlip(Guid.NewGuid()).WithRoute("first").WithRoute("second").Build();
        var sendOptions = new SendOptions().WithRoutingSlip(slip);
        var context = new MessageBrokerContext("message-id", new byte[] { 1 },
            new Dictionary<string, object> { [MessageContext.RoutingSlip] = sendOptions.MessageContext[MessageContext.RoutingSlip] },
            "receiver-path", CancellationToken.None, new JsonBodyConverter());

        Assert.True(context.TryGetRoutingSlip(out var detached));
        Assert.Equal(slip.Id, detached.Id);
        Assert.Equal(new[] { "first", "second" }, detached.Route.Select(step => step.DestinationPath));
    }

    [Fact]
    public async Task StartupGuard_PassesOnceAContextWasAdded()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddChatterCqrsWithExplicitHandlers(new ConfigurationBuilder().Build())
            .AddMessageBrokersWithExplicitReceivers()
            .WithAotJsonSerialization(PingJsonContext.Default);
        using var provider = services.BuildServiceProvider();

        var guard = provider.GetServices<Microsoft.Extensions.Hosting.IHostedService>().Single(s => s.GetType().Name == "AotJsonSerializationStartupGuard");

        await guard.StartAsync(TestContext.Current.CancellationToken);
    }
}
