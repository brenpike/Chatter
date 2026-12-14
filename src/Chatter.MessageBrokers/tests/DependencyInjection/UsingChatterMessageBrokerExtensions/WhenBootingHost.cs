#nullable disable

using Chatter.CQRS;
using Chatter.MessageBrokers.Configuration;
using Chatter.MessageBrokers.Receiving;
using Chatter.MessageBrokers.Reliability.Inbox;
using Chatter.MessageBrokers.Reliability.Outbox;
using Chatter.MessageBrokers.Recovery.CircuitBreaker;
using Chatter.MessageBrokers.Recovery.Retry;
using Chatter.MessageBrokers.Routing;
using Chatter.MessageBrokers.Sending;
using Chatter.MessageBrokers.Tests.Receiving.Fakes;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Moq;
using System;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Chatter.MessageBrokers.Tests.DependencyInjection.UsingChatterMessageBrokerExtensions
{
    /// <summary>
    /// End-to-end startup tests that boot the REAL Chatter DI graph (AddChatterCqrs -> AddMessageBrokers) over the
    /// existing in-memory infrastructure double and exercise both <c>ChatterMessageBrokerExtensions</c> registration
    /// wiring and the <c>BrokeredMessageReceiverBackgroundService</c> hosted-service lifecycle without any external
    /// broker.
    ///
    /// INVARIANT: assembly scanning is scoped explicitly to a marker assembly that contains NO
    /// <c>[BrokeredMessage]</c>-decorated <see cref="IMessage"/> types, so attribute-driven receiver discovery is
    /// deterministically empty and only the explicit <c>AddReceiver&lt;TMessage&gt;</c> route contributes receivers.
    /// <see cref="TestReceiverMessage"/> deliberately carries NO <c>[BrokeredMessage]</c> attribute (the attribute
    /// scan is assembly-global; introducing a decorated type here would pollute discovery across other test
    /// assemblies in the run).
    /// </summary>
    public class WhenBootingHost : Testing.Core.Context
    {
        // A CQRS message with NO [BrokeredMessage] attribute. Registered as a receiver only via the explicit
        // MessageBrokerOptionsBuilder.AddReceiver<TestReceiverMessage>(...) route.
        private class TestReceiverMessage : IMessage
        {
        }

        // The CQRS marker assembly is the Chatter.CQRS assembly, which contains no [BrokeredMessage]-decorated
        // IMessage types, so the attribute-driven receiver scan is deterministically empty. The explicit
        // AddReceiver route is the only contributor of receivers.
        private static readonly Assembly NoBrokeredMessageAssembly = typeof(IMessage).Assembly;

        private const string InfrastructureType = InMemoryMessagingInfrastructureProvider.InfrastructureType;

        // Builds the real Chatter graph over the in-memory infrastructure double. The supplied receiver double is
        // wrapped in a MessagingInfrastructure(type, receiverFactory, dispatcherFactory) registered as the single
        // IMessagingInfrastructure, so the REAL MessagingInfrastructureProvider resolves it by InfrastructureType.
        // optionsConfigurator runs against the live MessageBrokerOptionsBuilder (e.g. to AddReceiver or set a
        // transaction mode). Assembly scanning is scoped to NoBrokeredMessageAssembly on both CQRS and broker sides.
        private static ServiceProvider BuildProvider(
            InMemoryMessagingInfrastructureReceiver infraReceiver,
            Action<MessageBrokerOptionsBuilder> optionsConfigurator = null)
        {
            var configuration = new ConfigurationBuilder().Build();
            var services = new ServiceCollection();

            // A bare ServiceCollection has no logging; the receiver graph (MessagingInfrastructureProvider and the
            // hosted services it backs) depends on ILogger<T>, so register it up front.
            services.AddLogging();

            services.AddSingleton<IMessagingInfrastructure>(BuildInMemoryInfrastructure(infraReceiver));

            services
                .AddChatterCqrs(configuration, NoBrokeredMessageAssembly)
                .AddMessageBrokers(
                    optionsBuilder: optionsConfigurator,
                    receiverHandlerSourceBuilder: b => b.WithExplicitAssemblies(NoBrokeredMessageAssembly));

            return services.BuildServiceProvider();
        }

        // Mirrors InMemoryMessagingInfrastructureProvider's construction: wraps the in-memory receiver in a
        // MessagingInfrastructure whose Type matches the InfrastructureType supplied to AddReceiver, so the real
        // MessagingInfrastructureProvider resolves it.
        private static IMessagingInfrastructure BuildInMemoryInfrastructure(
            InMemoryMessagingInfrastructureReceiver infraReceiver)
        {
            var dispatcherFactory = new Mock<IMessagingInfrastructureDispatcherFactory>();
            dispatcherFactory.Setup(f => f.Create()).Returns(new Mock<IMessagingInfrastructureDispatcher>().Object);

            var receiverFactory = new Mock<IMessagingInfrastructureReceiverFactory>();
            receiverFactory.Setup(f => f.Create()).Returns(infraReceiver);

            return new MessagingInfrastructure(
                type: InfrastructureType,
                receiveInfrastructure: receiverFactory.Object,
                dispatchInfrastructure: dispatcherFactory.Object);
        }

        // Resolves the single discovered receiver background service for TestReceiverMessage from the registered
        // IHostedService singletons (it is registered as IHostedService, not BackgroundService).
        private static BrokeredMessageReceiverBackgroundService<TestReceiverMessage> ResolveReceiverHostedService(
            ServiceProvider provider)
            => provider.GetServices<IHostedService>()
                       .OfType<BrokeredMessageReceiverBackgroundService<TestReceiverMessage>>()
                       .Single();

        // Awaits a task bounded by a watchdog so a wiring regression fails promptly instead of hanging the run.
        private static async Task AwaitBoundedAsync(Task task, CancellationToken watchdog)
        {
            var watchdogTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using (watchdog.Register(() => watchdogTcs.TrySetCanceled(watchdog)))
            {
                var completed = await Task.WhenAny(task, watchdogTcs.Task);
                await completed; // surface OperationCanceledException if the watchdog fired first
            }
        }

        // ------------------------------------------------------------------ (1) service registrations

        [Fact]
        public void MustRegisterCoreMessageBrokerServices()
        {
            using var infraReceiver = NoMessages();
            using var provider = BuildProvider(infraReceiver);

            // Singletons resolvable from the root provider.
            provider.GetRequiredService<IMessagingInfrastructureProvider>()
                    .Should().BeOfType<MessagingInfrastructureProvider>();
            provider.GetRequiredService<MessageBrokerOptions>().Should().NotBeNull();

            // Scoped services must be resolved inside a scope, never from the root provider.
            using var scope = provider.CreateScope();
            var sp = scope.ServiceProvider;

            // IExternalDispatcher is replaced by the broker's BrokeredMessageDispatcher.
            sp.GetRequiredService<IExternalDispatcher>().Should().BeOfType<BrokeredMessageDispatcher>();
            sp.GetRequiredService<IBrokeredMessageDispatcher>().Should().BeOfType<BrokeredMessageDispatcher>();

            sp.GetRequiredService<IBrokeredMessageReceiverFactory>().Should().NotBeNull();

            // RouteMessagesToOutbox defaults false, so the non-outbox router branch is registered.
            sp.GetRequiredService<IRouteBrokeredMessages>().Should().BeOfType<BrokeredMessageRouter>();

            sp.GetRequiredService<IBrokeredMessageOutbox>()
              .Should().BeOfType<Chatter.MessageBrokers.Reliability.InMemoryBrokeredMessageOutbox>();
            sp.GetRequiredService<IBrokeredMessageInbox>().Should().BeOfType<InMemoryBrokeredMessageInbox>();

            sp.GetRequiredService<IBodyConverterFactory>().Should().NotBeNull();
            sp.GetServices<IBrokeredMessageBodyConverter>().Should().HaveCountGreaterThanOrEqualTo(2);
        }

        // ------------------------------------------------------------------ (2) options binding

        [Fact]
        public void MustBindMessageBrokerOptionsWithDefaults()
        {
            using var infraReceiver = NoMessages();
            using var provider = BuildProvider(infraReceiver);

            var options = provider.GetRequiredService<MessageBrokerOptions>();

            options.Should().NotBeNull();
            options.Reliability.Should().NotBeNull();
            options.Recovery.Should().NotBeNull();
            options.TransactionMode.Should().Be(TransactionMode.ReceiveOnly);
        }

        [Fact]
        public void MustFlowConfiguredTransactionModeThroughOptions()
        {
            using var infraReceiver = NoMessages();
            using var provider = BuildProvider(
                infraReceiver,
                optionsConfigurator: b => b.WithTransactionMode(TransactionMode.FullAtomicityViaInfrastructure));

            provider.GetRequiredService<MessageBrokerOptions>()
                    .TransactionMode.Should().Be(TransactionMode.FullAtomicityViaInfrastructure);
        }

        // ------------------------------------------------------------------ (3) receiver discovery (deterministic)

        [Fact]
        public void MustDiscoverExactlyOneReceiverWhenOneIsAdded()
        {
            using var infraReceiver = NoMessages();
            using var provider = BuildProvider(
                infraReceiver,
                optionsConfigurator: b => b.AddReceiver<TestReceiverMessage>(
                    receiverPath: "test-queue",
                    infrastructureType: InfrastructureType));

            provider.GetServices<IHostedService>()
                    .OfType<BrokeredMessageReceiverBackgroundService<TestReceiverMessage>>()
                    .Should().ContainSingle();

            var registry = provider.GetRequiredService<IDiscoveredReceiverRegistry>();
            registry.DiscoveredReceivers.Should().ContainSingle();
            var retained = registry.DiscoveredReceivers.Single();
            retained.MessageReceiverPath.Should().Be("test-queue");
            retained.InfrastructureType.Should().Be(InfrastructureType);
        }

        [Fact]
        public void MustRegisterTwoIndependentReceiversWhenAddReceiverIsCalledTwiceForTheSameMessageType()
        {
            // Documents pre-existing, unchanged behavior: AddReceiver<TMessage> has no duplicate-registration
            // guard, on this call or the reflective scan route it shares a registry with. Calling it twice for
            // the same TMessage yields two independent hosted services, not a replace or a throw.
            using var infraReceiver = NoMessages();
            using var provider = BuildProvider(
                infraReceiver,
                optionsConfigurator: b =>
                {
                    b.AddReceiver<TestReceiverMessage>(receiverPath: "test-queue-1", infrastructureType: InfrastructureType);
                    b.AddReceiver<TestReceiverMessage>(receiverPath: "test-queue-2", infrastructureType: InfrastructureType);
                });

            provider.GetServices<IHostedService>()
                    .OfType<BrokeredMessageReceiverBackgroundService<TestReceiverMessage>>()
                    .Should().HaveCount(2);

            var registry = provider.GetRequiredService<IDiscoveredReceiverRegistry>();
            registry.DiscoveredReceivers.Select(r => r.MessageReceiverPath)
                    .Should().BeEquivalentTo(new[] { "test-queue-1", "test-queue-2" });
        }

        [Fact]
        public void MustDiscoverNoReceiversWhenNoneAreAdded()
        {
            using var infraReceiver = NoMessages();
            using var provider = BuildProvider(infraReceiver);

            provider.GetServices<IHostedService>()
                    .OfType<BrokeredMessageReceiverBackgroundService<TestReceiverMessage>>()
                    .Should().BeEmpty();

            // The registry is registered only when at least one receiver is discovered; with none added it may be
            // absent. When present, it must hold no receivers.
            var registry = provider.GetService<IDiscoveredReceiverRegistry>();
            (registry?.DiscoveredReceivers ?? Array.Empty<ReceiverOptions>()).Should().BeEmpty();
        }

        // ------------------------------------------------------------------ (4) hosted start/stop lifecycle

        [Fact]
        public async Task MustStartAndStopDiscoveredReceiverHostedServiceCleanly()
        {
            // Enqueue one message so the discovered receiver provably pumps: Drained completes when the receive loop
            // dequeues it (before dispatch), proving the hosted service drove the in-memory receiver end-to-end.
            using var infraReceiver = new InMemoryMessagingInfrastructureReceiver(expectedMessageCount: 1);
            infraReceiver.Enqueue(BuildContext());

            using var provider = BuildProvider(
                infraReceiver,
                optionsConfigurator: b => b.AddReceiver<TestReceiverMessage>(
                    receiverPath: "test-queue",
                    infrastructureType: InfrastructureType));

            var hostedService = (IHostedService)ResolveReceiverHostedService(provider);

            using var watchdog = new CancellationTokenSource(TimeSpan.FromSeconds(10));

            // StartAsync returns deterministically once the receiver goes live (ReceivingStarted completes).
            await AwaitBoundedAsync(hostedService.StartAsync(watchdog.Token), watchdog.Token);

            // The pump drove the in-memory receiver: it initialized and dequeued the enqueued message.
            await AwaitBoundedAsync(infraReceiver.Drained, watchdog.Token);
            infraReceiver.CallLog.Should().Contain(ReceiverCall.Initialize);
            infraReceiver.CallLog.Should().Contain(ReceiverCall.Receive);

            // StopAsync unwinds the loop (empty-queue receive parks on Task.Delay(Infinite, token) and cancels
            // cleanly) and tears the receiver down. The infrastructure receiver is async-disposed on unwind, which
            // is the observable clean-teardown signal through this hosted-service path.
            await AwaitBoundedAsync(hostedService.StopAsync(watchdog.Token), watchdog.Token);
            infraReceiver.CallLog.Should().Contain(ReceiverCall.Dispose);
        }

        // ------------------------------------------------------------------ (5) default transience classification

        [Fact]
        public void MustRegisterSeparateDefaultProvidersForRetryAndCircuitBreaker()
        {
            using var infraReceiver = NoMessages();
            using var provider = BuildProvider(infraReceiver);

            var retryProvider = provider.GetRequiredService<IRetryExceptionPredicatesProvider>();
            var circuitBreakerProvider = provider.GetRequiredService<ICircuitBreakerExceptionPredicatesProvider>();

            // INVARIANT: "should we retry this?" and "should this trip the circuit?" must be independently
            // replaceable, so no single type may answer both questions.
            retryProvider.GetType().Should().NotBe(circuitBreakerProvider.GetType());
            retryProvider.Should().NotBeAssignableTo<ICircuitBreakerExceptionPredicatesProvider>();
            circuitBreakerProvider.Should().NotBeAssignableTo<IRetryExceptionPredicatesProvider>();
        }

        [Theory]
        [InlineData("retry")]
        [InlineData("timeout")]
        [InlineData("time out")]
        [InlineData("rerun")]
        [InlineData("internal server error")]
        [InlineData("waiting")]
        [InlineData("wait until")]
        [InlineData("service unavailable")]
        public void MustNotClassifyByExceptionMessageText(string retiredSubstring)
        {
            using var infraReceiver = NoMessages();
            using var provider = BuildProvider(infraReceiver);

            // A handler exception that echoes message-body content must never be classified transient: doing so
            // lets one poison message exhaust the retry budget and open the receiver-wide circuit breaker.
            var messageEchoingException = new Exception($"handler failed while processing '{retiredSubstring}'");

            provider.GetRequiredService<IRetryExceptionEvaluator>()
                    .ShouldRetry(messageEchoingException).Should().BeFalse();
            provider.GetRequiredService<ICircuitBreakerExceptionEvaluator>()
                    .ShouldTrip(messageEchoingException).Should().BeFalse();
        }

        [Fact]
        public void MustNotReadExceptionTextAtAllWhenClassifying()
        {
            using var infraReceiver = NoMessages();
            using var provider = BuildProvider(infraReceiver);

            // INVARIANT: no SHIPPED DEFAULT predicate reads exception TEXT. Asserting only over the eight retired
            // substrings pins those VALUES, not the invariant — a future default reading Message, ToString() or an
            // inner exception's message with any OTHER content would still pass. Every text accessor on this
            // exception throws, so the ACCESS itself fails the test, whatever string a predicate looks for.
            var textAccessFails = new TextAccessIsAFailure(new TextAccessIsAFailure());

            provider.GetRequiredService<IRetryExceptionEvaluator>()
                    .ShouldRetry(textAccessFails).Should().BeFalse();
            provider.GetRequiredService<ICircuitBreakerExceptionEvaluator>()
                    .ShouldTrip(textAccessFails).Should().BeFalse();
        }

        // ------------------------------------------------------------------ (6) reliability read at registration

        [Fact]
        public void MustRouteToOutboxAndPollWhenReliabilityOptionsEnableThem()
        {
            using var infraReceiver = NoMessages();
            using var provider = BuildProvider(
                infraReceiver,
                optionsConfigurator: b => b.AddReliabilityOptions(
                    r => r.WithOutboxRouting().WithOutboxPollingProcessor(outboxProcessingIntervalInMilliseconds: 1234)));

            // INVARIANT: AddMessageBrokers picks the outbox hosted service and the IRouteBrokeredMessages
            // implementation by reading options.Reliability at REGISTRATION time, before any provider exists. The
            // reliability sub-builder is retained and composed during the options build, so a Reliability facet that
            // was empty at the moment of that read would silently take the default arm on both decisions. Pinning the
            // published facet AND both registrations together fails if the facet the extension read was not the
            // finalized one.
            var reliability = provider.GetRequiredService<MessageBrokerOptions>().Reliability;
            reliability.RouteMessagesToOutbox.Should().BeTrue();
            reliability.EnableOutboxPollingProcessor.Should().BeTrue();
            reliability.OutboxProcessingIntervalInMilliseconds.Should().Be(1234);

            provider.GetServices<IHostedService>().Should().ContainSingle(s => s is BrokeredMessageOutboxProcessor);

            using var scope = provider.CreateScope();
            scope.ServiceProvider.GetRequiredService<IRouteBrokeredMessages>()
                 .Should().BeOfType<OutboxBrokeredMessageRouter>();
        }

        [Fact]
        public void MustRouteDirectlyAndNotPollWhenReliabilityOptionsLeaveTheOutboxDisabled()
        {
            using var infraReceiver = NoMessages();
            using var provider = BuildProvider(
                infraReceiver,
                optionsConfigurator: b => b.AddReliabilityOptions(r => r.WithInMemoryOutboxTimeToLive(9)));

            // The opposite arm of the SAME registration-time read, configured through the same retained sub-builder.
            // MinutesToLiveInMemory is set to a non-default value so the facet is provably populated: "outbox off"
            // here means the finalized facet said off, not that the extension read an empty facet.
            var reliability = provider.GetRequiredService<MessageBrokerOptions>().Reliability;
            reliability.MinutesToLiveInMemory.Should().Be(9);
            reliability.RouteMessagesToOutbox.Should().BeFalse();
            reliability.EnableOutboxPollingProcessor.Should().BeFalse();

            provider.GetServices<IHostedService>().Should().NotContain(s => s is BrokeredMessageOutboxProcessor);

            using var scope = provider.CreateScope();
            scope.ServiceProvider.GetRequiredService<IRouteBrokeredMessages>()
                 .Should().BeOfType<BrokeredMessageRouter>();
        }

        // ------------------------------------------------------------------ (7) recovery publish precedes defaults

        [Fact]
        public void MustResolveConfiguredRetryDelayStrategyNotThePresenceGatedDefault()
        {
            using var infraReceiver = NoMessages();
            using var provider = BuildProvider(
                infraReceiver,
                optionsConfigurator: b => b.AddRecoveryOptions(r => r.UseConstantDelayRecovery(250)));

            // INVARIANT: MessageBrokerOptionsBuilder.Build() must actually Publish the recovery sub-builder's
            // configured IRetryDelayStrategy via Replace (RemoveAll+Add), so it always wins over
            // ChatterMessageBrokerExtensions' own presence-gated AddIfNotRegistered<IRetryDelayStrategy,
            // NoDelayRetry> default regardless of call order. What this pins is that Publish's Replace call fires at
            // all, and that the default stays presence-gated rather than becoming an unconditional Replace/Add of
            // its own - either regression would let NoDelayRetry silently win over a consumer's configured strategy.
            // ConstantDelayRetry is asserted (not NoDelayRetry) because NoDelayRetry is ALSO the shipped default: a
            // test configuring UseNoDelayRecovery would pass whether or not Publish actually ran, so it cannot
            // distinguish a genuine publish from a silently-won default.
            using var scope = provider.CreateScope();
            scope.ServiceProvider.GetRequiredService<IRetryDelayStrategy>()
                 .Should().BeOfType<ConstantDelayRetry>();
        }

        // ------------------------------------------------------------------ helpers

        private static InMemoryMessagingInfrastructureReceiver NoMessages()
            => new InMemoryMessagingInfrastructureReceiver(expectedMessageCount: 0);

        // Builds a MessageBrokerContext whose body deserialises as TestReceiverMessage; dispatch of an unhandled
        // message faults AFTER Drained fires (Drained completes at dequeue), so awaiting Drained stays deterministic.
        private static Chatter.MessageBrokers.Context.MessageBrokerContext BuildContext()
        {
            var converter = new JsonBodyConverter();
            return new Chatter.MessageBrokers.Context.MessageBrokerContext(
                messageId: Guid.NewGuid().ToString(),
                body: converter.Convert(new TestReceiverMessage()),
                applicationProperties: new System.Collections.Generic.Dictionary<string, object>(),
                messageReceiverPath: "test-queue",
                receiverCancellationToken: CancellationToken.None,
                bodyConverter: converter);
        }

        /// <summary>
        /// An exception whose every TEXT accessor throws. Handing it to a classification path turns any read of
        /// exception text into a test failure, so what gets pinned is "no default predicate reads text at all"
        /// rather than "no default predicate matches these particular strings".
        /// </summary>
        private sealed class TextAccessIsAFailure : Exception
        {
            public TextAccessIsAFailure(Exception innerException = null)
                : base(message: null, innerException: innerException)
            { }

            public override string Message
                => throw new InvalidOperationException("A default transience predicate read Exception.Message.");

            public override string StackTrace
                => throw new InvalidOperationException("A default transience predicate read Exception.StackTrace.");

            public override string ToString()
                => throw new InvalidOperationException("A default transience predicate called Exception.ToString().");
        }
    }
}
