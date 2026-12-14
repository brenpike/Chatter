using Chatter.CQRS.Commands;
using Chatter.CQRS.DependencyInjection;
using Chatter.CQRS.Events;
using Chatter.MessageBrokers;
using Chatter.MessageBrokers.AzureServiceBus;
using Chatter.MessageBrokers.AzureServiceBus.DependencyInjection;
using Chatter.MessageBrokers.AzureServiceBus.Options;
using Chatter.MessageBrokers.AzureServiceBus.Receiving;
using Chatter.MessageBrokers.AzureServiceBus.Receiving.CircuitBreaker;
using Chatter.MessageBrokers.AzureServiceBus.Receiving.Retry;
using Chatter.MessageBrokers.AzureServiceBus.Sending;
using Chatter.MessageBrokers.Configuration;
using Chatter.MessageBrokers.Receiving;
using Chatter.MessageBrokers.Recovery.CircuitBreaker;
using Chatter.MessageBrokers.Recovery.Retry;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using ServiceBusClient = Azure.Messaging.ServiceBus.ServiceBusClient;
using ServiceBusClientOptions = Azure.Messaging.ServiceBus.ServiceBusClientOptions;
using ServiceBusConnectionStringProperties = Azure.Messaging.ServiceBus.ServiceBusConnectionStringProperties;

namespace Microsoft.Extensions.DependencyInjection
{
    public static class ChatterAzureServiceBusExtensions
    {
        /// <summary>
        /// Adds Azure Service Bus as messaging infrastructure for Chatter.MessageBrokers. <see cref="ServiceBusOptions"/> configured via configuration.
        /// </summary>
        /// <param name="builder"></param>
        /// <param name="configSectionName"></param>
        /// <returns></returns>
        public static IChatterBuilder AddAzureServiceBus(this IChatterBuilder builder, Action<ServiceBusOptionsBuilder> optionsBuilder = null)
        {
            var optBuilder = ServiceBusOptionsBuilder.Create(builder.Services, builder.Configuration);
            optionsBuilder?.Invoke(optBuilder);
            var options = optBuilder.Build();
            return AddAzureServiceBus(builder, options);
        }

        private static IChatterBuilder AddAzureServiceBus(this IChatterBuilder builder, ServiceBusOptions options)
        {
            // TRANSIENT, not scoped and not singleton: a SCOPED instance cannot be handed out by the
            // singleton IMessagingInfrastructure below without outliving the scope that owns it. Every
            // dependency of this type is registered as a singleton BY THIS MODULE OR BY CORE, so a transient
            // instance resolved from the root provider has no scoped member to strand. That is a property of
            // these registrations, not a type-level guarantee: a CONSUMER that re-registers one at Scoped
            // moves this site out of it, and ADR-0022 records what happens then.
            //
            // The RECEIVER is deliberately NOT registered here. See the sole-disposer INVARIANT on the
            // IMessagingInfrastructure descriptor below.
            builder.Services.AddTransient<ServiceBusMessageSender>();

            // Ensure the receiver registry exists even when no receivers were configured (e.g. a send-only
            // host), so the shared-client factory can always resolve it. AddQueueReceiver/AddTopicSubscription
            // run before this (the options delegate completes before AddAzureServiceBus(builder, options)),
            // so any populated registry is reused here rather than replaced.
            var receiverRegistry = GetOrAddReceiverRegistry(builder.Services);

            // Fold attribute-registered receivers ([BrokeredMessageAttribute] assembly scan) into the ASB
            // receiver registry and stamp each receiver's effective MaxConcurrentCalls. This runs at registration time, before
            // the shared-client factory reads the registry at lazy resolve. `options` (the built ServiceBusOptions)
            // is the only place the finalized global MaxConcurrentCalls is known — it is resolved at
            // optBuilder.Build(), AFTER the receiver-registration options delegate has already run.
            PopulateFromDiscoveredReceivers(builder.Services, receiverRegistry, options);

            // INVARIANT: a single shared ServiceBusClient per namespace. The client is a singleton built once
            // from ServiceBusOptions; receivers and senders are created off this one client. The client is
            // registered via a factory delegate (not as a pre-built implementation instance) so the container
            // OWNS it: Microsoft DI disposes only the singletons it creates, so factory registration ensures
            // the client — and the senders cached off it — are disposed on provider teardown (e.g. when
            // apps/tests dispose and rebuild the service provider).
            //
            // The factory reads the receiver registry at lazy build-time (after all AddQueueReceiver/
            // AddTopicSubscription calls have run, before the first hosted-service pump starts) to compute the
            // effective cross-entity-transactions flag and to enforce the single-top-level-entity guard. It
            // reads ReceiverOptions FROM THE REGISTRY, never re-entering DI to resolve receivers.
            builder.Services.AddSingleton(sp =>
            {
                var registry = sp.GetRequiredService<ServiceBusReceiverRegistry>();
                var globalTransactionMode = sp.GetRequiredService<MessageBrokerOptions>().TransactionMode;
                var enableCrossEntityTransactions = ResolveEffectiveCrossEntityTransactions(options, registry, globalTransactionMode);
                return CreateSharedClient(options, enableCrossEntityTransactions);
            });
            builder.Services.AddSingleton<IServiceBusMessageSenderFactory>(sp =>
                new AzureSdkMessageSenderFactory(sp.GetRequiredService<ServiceBusClient>()));
            builder.Services.AddSingleton<AzureServiceBusEntityPathBuilder>();

            builder.Services.AddSingleton<ICircuitBreakerExceptionPredicatesProvider, ServiceBusCircuitBreakerExceptionPredicatesProvider>();
            builder.Services.AddSingleton<IRetryExceptionPredicatesProvider, ServiceBusRetryExceptionPredicatesProvider>();

            builder.Services.AddSingleton<IMessagingInfrastructure>(sp =>
            {
                // Folded receiver/dispatcher factory captured directly in this infrastructure's
                // descriptor (NOT resolved from the container by the shared MessagingInfrastructureFactory
                // type), so each broker keeps its own factory under multi-broker registration.
                //
                // INVARIANT: SOLE-DISPOSER OWNERSHIP of the receiver. The component whose lifetime bounds
                // the receive pump is the receiver's ONLY disposer, because only it knows the pump has
                // stopped. That is why the receiver is CONSTRUCTED here rather than registered as a
                // container service: ActivatorUtilities.CreateInstance does not enlist it for container
                // disposal, so the container never constructs the receiver and is therefore not a disposer
                // of it at all. This makes impossible a teardown of the Azure Service Bus receiver ordered
                // by a disposer that does not know whether the pump has stopped — the container cannot
                // order one. The shape and the rationale are the RabbitMQ fold's, mirrored verbatim (see
                // src/Chatter.MessageBrokers.RabbitMQ/src/Chatter.MessageBrokers.RabbitMQ/DependencyInjection/Extensions.cs),
                // and the ownership principle is ADR-0022's: the component that bounds the graph owns it.
                //
                // INVARIANT: these delegates open NO scope — the Azure Service Bus case of the core rule
                // stated at ChatterMessageBrokerExtensions.AddReceiverImpl (see
                // src/Chatter.MessageBrokers/src/Chatter.MessageBrokers/DependencyInjection/ChatterMessageBrokerExtensions.cs),
                // which this INHERITS rather than restates: a registration factory must never open a DI
                // scope whose resolved graph escapes the factory delegate. A scope opened here would be
                // disposed as the delegate returns, disposing the instance it just built and handing the
                // caller a dead one. Constructing the receiver against the captured root provider, and
                // resolving the transient sender from it, is safe because both graphs have only singleton
                // dependencies AS REGISTERED HERE AND IN CORE — a property of the graph, checkable at those
                // registrations, not a type-level guarantee. ADR-0022 records the residual this leaves: a
                // consumer scoped override of either graph's dependency is root-captured (or rejected under
                // host scope validation) rather than stranded.
                var infrastructureFactory = new MessagingInfrastructureFactory(
                    () => ActivatorUtilities.CreateInstance<ServiceBusReceiver>(sp),
                    () => sp.GetRequiredService<ServiceBusMessageSender>());
                var pathBuilder = sp.GetRequiredService<AzureServiceBusEntityPathBuilder>();
                return new MessagingInfrastructure(ASBMessageContext.InfrastructureType, infrastructureFactory, infrastructureFactory, pathBuilder);
            });

            return builder;
        }

        // Computes the EFFECTIVE cross-entity-transactions flag for the shared client and enforces the
        // single-top-level-entity startup guard. Cross-entity is ON when explicitly opted in via
        // ServiceBusOptions OR when any registered receiver's EFFECTIVE transaction mode is
        // FullAtomicityViaInfrastructure (which depends on it). A receiver with no per-call mode inherits the
        // global MessageBrokerOptions.TransactionMode, so globalTransactionMode is folded into that
        // per-receiver effective-mode computation. When ON, Azure Service Bus pins the client to ONE
        // top-level entity, so registering more than one distinct top-level receiver entity (queue name /
        // topic name; subscriptions on the same topic count once) is unsupportable — fail fast and loud at
        // startup rather than letting the SDK silently fail the second receiver.
        private static bool ResolveEffectiveCrossEntityTransactions(ServiceBusOptions options, ServiceBusReceiverRegistry registry, TransactionMode globalTransactionMode)
        {
            var effective = options.EnableCrossEntityTransactions || registry.AnyRequiresCrossEntityTransactions(globalTransactionMode);
            if (!effective)
            {
                return false;
            }

            var distinctTopLevelEntities = registry.DistinctTopLevelEntities();
            if (distinctTopLevelEntities.Count > 1)
            {
                var entityList = string.Join(", ", distinctTopLevelEntities);
                throw new InvalidOperationException(
                    $"Azure Service Bus cross-entity transactions support only a single top-level receiver entity per host; found: {entityList}. Disable cross-entity (default) or consolidate receivers.");
            }

            return true;
        }

        // Builds the single shared ServiceBusClient for the namespace from ServiceBusOptions. A null
        // TokenCredential means SAS auth via the connection string; a non-null TokenCredential authenticates
        // against the fully-qualified namespace derived from the connection string's Endpoint. Cross-entity
        // transactions are enabled on the client (per the resolved effective flag) so the send + the
        // receiver's settle enlist in one transaction, and the configured RetryOptions (when present) are
        // carried onto the client.
        private static ServiceBusClient CreateSharedClient(ServiceBusOptions options, bool enableCrossEntityTransactions)
        {
            var clientOptions = new ServiceBusClientOptions
            {
                EnableCrossEntityTransactions = enableCrossEntityTransactions,
            };
            if (options.RetryOptions != null)
            {
                clientOptions.RetryOptions = options.RetryOptions;
            }

            if (options.TokenCredential is null)
            {
                return new ServiceBusClient(options.ConnectionString, clientOptions);
            }

            var fullyQualifiedNamespace = ServiceBusConnectionStringProperties.Parse(options.ConnectionString).FullyQualifiedNamespace;
            return new ServiceBusClient(fullyQualifiedNamespace, options.TokenCredential, clientOptions);
        }

        public static ServiceBusOptionsBuilder AddTopicSubscription<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.Interfaces)] TMessage>(this ServiceBusOptionsBuilder builder,
                                                                              string topicName,
                                                                              string subscriptionName,
                                                                              string errorQueuePath = null,
                                                                              string description = null,
                                                                              TransactionMode? transactionMode = null,
                                                                              int maxReceiveAttempts = 10)
            where TMessage : class, IEvent
            => AddTopicSubscriptionCore<TMessage>(builder, topicName, subscriptionName, maxConcurrentCalls: null,
                                                  errorQueuePath: errorQueuePath, description: description,
                                                  transactionMode: transactionMode, maxReceiveAttempts: maxReceiveAttempts);

        // Per-receiver-concurrency sibling of AddTopicSubscription. maxConcurrentCalls is how many messages this
        // subscription may process at once; omitting it (the overload above) inherits the global
        // ServiceBusOptions.MaxConcurrentCalls.
        //
        // INVARIANT: maxConcurrentCalls is REQUIRED and NON-NULLABLE here, and both properties are load-bearing
        // for overload resolution.
        //   REQUIRED keeps an existing call that omits the argument from being applicable to this overload at
        //   all, so it binds the overload above exactly as before instead of going ambiguous between two
        //   candidates that both need default substitution.
        //   NON-NULLABLE keeps an existing call that passes a POSITIONAL null in this slot unambiguous: `null`
        //   converts to both `string` and `int?` with neither a better conversion target (CS0121), but has no
        //   conversion to `int`, so `("topic", "sub", null)` is simply not applicable here and binds the overload
        //   above. Argument TYPE alone does NOT separate the two candidates — that reasoning is what shipped the
        //   ambiguity this shape now avoids.
        // The residual is the literal `default`, which converts to every type and so remains ambiguous in this
        // position; such a call must state a typed value or omit the argument.
        //
        // It sits IMMEDIATELY AFTER the required path parameters rather than last so the parameters that follow
        // keep their defaults (C# forbids an optional parameter AHEAD of a required one, which is what a trailing
        // position would force): stating just this one knob costs one argument, not four placeholders.
        public static ServiceBusOptionsBuilder AddTopicSubscription<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.Interfaces)] TMessage>(this ServiceBusOptionsBuilder builder,
                                                                              string topicName,
                                                                              string subscriptionName,
                                                                              int maxConcurrentCalls,
                                                                              string errorQueuePath = null,
                                                                              string description = null,
                                                                              TransactionMode? transactionMode = null,
                                                                              int maxReceiveAttempts = 10)
            where TMessage : class, IEvent
            => AddTopicSubscriptionCore<TMessage>(builder, topicName, subscriptionName, maxConcurrentCalls,
                                                  errorQueuePath: errorQueuePath, description: description,
                                                  transactionMode: transactionMode, maxReceiveAttempts: maxReceiveAttempts);

        // The single registration body behind both AddTopicSubscription overloads. It keeps maxConcurrentCalls
        // NULLABLE — null means "stated nothing, inherit the global" — which is the shape the registry lookup and
        // the below-1 guard speak; only the PUBLIC per-receiver overload narrows it to a non-nullable int, and
        // purely to keep overload resolution unambiguous.
        private static ServiceBusOptionsBuilder AddTopicSubscriptionCore<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.Interfaces)] TMessage>(ServiceBusOptionsBuilder builder,
                                                                                   string topicName,
                                                                                   string subscriptionName,
                                                                                   int? maxConcurrentCalls,
                                                                                   string errorQueuePath,
                                                                                   string description,
                                                                                   TransactionMode? transactionMode,
                                                                                   int maxReceiveAttempts)
            where TMessage : class, IEvent
        {
            GuardStatedMaxConcurrentCalls(maxConcurrentCalls);
            // The TOPIC is the top-level entity Azure Service Bus pins a cross-entity transaction to; two
            // subscriptions on the same topic share one top-level entity. The SUBSCRIPTION name is the
            // receiver path that distinguishes this receiver from another subscription on the same topic for
            // the per-receiver session lookup.
            GetOrAddReceiverRegistry(builder.Services).Register(topicName, subscriptionName, transactionMode, maxConcurrentCalls: maxConcurrentCalls);
            builder.Services.AddReceiver<TMessage>(subscriptionName, errorQueuePath, description, topicName, transactionMode, ASBMessageContext.InfrastructureType, maxReceiveAttempts: maxReceiveAttempts);
            return builder;
        }

        public static ServiceBusOptionsBuilder AddQueueReceiver<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.Interfaces)] TMessage>(this ServiceBusOptionsBuilder builder,
                                                                          string queueName,
                                                                          string errorQueuePath = null,
                                                                          string description = null,
                                                                          TransactionMode? transactionMode = null,
                                                                          int maxReceiveAttempts = 10)
            where TMessage : class, ICommand
            => AddQueueReceiverCore<TMessage>(builder, queueName, maxConcurrentCalls: null,
                                              errorQueuePath: errorQueuePath, description: description,
                                              transactionMode: transactionMode, maxReceiveAttempts: maxReceiveAttempts);

        // Per-receiver-concurrency sibling of AddQueueReceiver. maxConcurrentCalls is how many messages this
        // queue receiver may process at once; omitting it (the overload above) inherits the global
        // ServiceBusOptions.MaxConcurrentCalls. See AddTopicSubscription for why this parameter is REQUIRED,
        // NON-NULLABLE and not trailing.
        public static ServiceBusOptionsBuilder AddQueueReceiver<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.Interfaces)] TMessage>(this ServiceBusOptionsBuilder builder,
                                                                          string queueName,
                                                                          int maxConcurrentCalls,
                                                                          string errorQueuePath = null,
                                                                          string description = null,
                                                                          TransactionMode? transactionMode = null,
                                                                          int maxReceiveAttempts = 10)
            where TMessage : class, ICommand
            => AddQueueReceiverCore<TMessage>(builder, queueName, maxConcurrentCalls,
                                              errorQueuePath: errorQueuePath, description: description,
                                              transactionMode: transactionMode, maxReceiveAttempts: maxReceiveAttempts);

        // The single registration body behind both AddQueueReceiver overloads; nullable maxConcurrentCalls for
        // the same reason as AddTopicSubscriptionCore.
        private static ServiceBusOptionsBuilder AddQueueReceiverCore<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.Interfaces)] TMessage>(ServiceBusOptionsBuilder builder,
                                                                               string queueName,
                                                                               int? maxConcurrentCalls,
                                                                               string errorQueuePath,
                                                                               string description,
                                                                               TransactionMode? transactionMode,
                                                                               int maxReceiveAttempts)
            where TMessage : class, ICommand
        {
            GuardStatedMaxConcurrentCalls(maxConcurrentCalls);
            // The QUEUE is itself the top-level entity Azure Service Bus pins a cross-entity transaction to,
            // and is its own receiver path for the per-receiver session lookup.
            GetOrAddReceiverRegistry(builder.Services).Register(queueName, queueName, transactionMode, maxConcurrentCalls: maxConcurrentCalls);
            builder.Services.AddReceiver<TMessage>(queueName, errorQueuePath, description, queueName, transactionMode, ASBMessageContext.InfrastructureType, maxReceiveAttempts: maxReceiveAttempts);
            return builder;
        }

        // Session-mode sibling of AddTopicSubscription: registers a session-enabled topic subscription. Mirrors
        // AddTopicSubscription exactly, marking the receiver session-mode in the registry (RequiresSession=true)
        // so ServiceBusReceiver.CreateProductionReceiver selects the session adapter for the topic.
        public static ServiceBusOptionsBuilder AddSessionTopicSubscription<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.Interfaces)] TMessage>(this ServiceBusOptionsBuilder builder,
                                                                                     string topicName,
                                                                                     string subscriptionName,
                                                                                     string errorQueuePath = null,
                                                                                     string description = null,
                                                                                     TransactionMode? transactionMode = null,
                                                                                     int maxReceiveAttempts = 10)
            where TMessage : class, IEvent
            => AddSessionTopicSubscriptionCore<TMessage>(builder, topicName, subscriptionName, maxConcurrentCalls: null,
                                                         errorQueuePath: errorQueuePath, description: description,
                                                         transactionMode: transactionMode, maxReceiveAttempts: maxReceiveAttempts);

        // Per-receiver-concurrency sibling of AddSessionTopicSubscription. In SESSION mode maxConcurrentCalls is
        // how many SESSIONS this subscription holds at once (ADR-0014) — each held session is still served one
        // message at a time; omitting it (the overload above) inherits the global
        // ServiceBusOptions.MaxConcurrentCalls. See AddTopicSubscription for why this parameter is REQUIRED,
        // NON-NULLABLE and not trailing.
        public static ServiceBusOptionsBuilder AddSessionTopicSubscription<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.Interfaces)] TMessage>(this ServiceBusOptionsBuilder builder,
                                                                                     string topicName,
                                                                                     string subscriptionName,
                                                                                     int maxConcurrentCalls,
                                                                                     string errorQueuePath = null,
                                                                                     string description = null,
                                                                                     TransactionMode? transactionMode = null,
                                                                                     int maxReceiveAttempts = 10)
            where TMessage : class, IEvent
            => AddSessionTopicSubscriptionCore<TMessage>(builder, topicName, subscriptionName, maxConcurrentCalls,
                                                         errorQueuePath: errorQueuePath, description: description,
                                                         transactionMode: transactionMode, maxReceiveAttempts: maxReceiveAttempts);

        // The single registration body behind both AddSessionTopicSubscription overloads; nullable
        // maxConcurrentCalls for the same reason as AddTopicSubscriptionCore.
        private static ServiceBusOptionsBuilder AddSessionTopicSubscriptionCore<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.Interfaces)] TMessage>(ServiceBusOptionsBuilder builder,
                                                                                          string topicName,
                                                                                          string subscriptionName,
                                                                                          int? maxConcurrentCalls,
                                                                                          string errorQueuePath,
                                                                                          string description,
                                                                                          TransactionMode? transactionMode,
                                                                                          int maxReceiveAttempts)
            where TMessage : class, IEvent
        {
            GuardStatedMaxConcurrentCalls(maxConcurrentCalls);
            // The TOPIC is the top-level entity Azure Service Bus pins a cross-entity transaction to; two
            // subscriptions on the same topic share one top-level entity. The SUBSCRIPTION name is the
            // receiver path that marks THIS subscription session-mode without affecting a sibling normal
            // subscription on the same topic.
            GetOrAddReceiverRegistry(builder.Services).Register(topicName, subscriptionName, transactionMode, requiresSession: true, maxConcurrentCalls: maxConcurrentCalls);
            builder.Services.AddReceiver<TMessage>(subscriptionName, errorQueuePath, description, topicName, transactionMode, ASBMessageContext.InfrastructureType, maxReceiveAttempts: maxReceiveAttempts);
            return builder;
        }

        // Session-mode sibling of AddQueueReceiver: registers a session-enabled queue receiver. Mirrors
        // AddQueueReceiver exactly, marking the receiver session-mode in the registry (RequiresSession=true) so
        // ServiceBusReceiver.CreateProductionReceiver selects the session adapter for the queue.
        public static ServiceBusOptionsBuilder AddSessionQueueReceiver<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.Interfaces)] TMessage>(this ServiceBusOptionsBuilder builder,
                                                                                 string queueName,
                                                                                 string errorQueuePath = null,
                                                                                 string description = null,
                                                                                 TransactionMode? transactionMode = null,
                                                                                 int maxReceiveAttempts = 10)
            where TMessage : class, ICommand
            => AddSessionQueueReceiverCore<TMessage>(builder, queueName, maxConcurrentCalls: null,
                                                     errorQueuePath: errorQueuePath, description: description,
                                                     transactionMode: transactionMode, maxReceiveAttempts: maxReceiveAttempts);

        // Per-receiver-concurrency sibling of AddSessionQueueReceiver. In SESSION mode maxConcurrentCalls is how
        // many SESSIONS this receiver holds at once (ADR-0014) — each held session is still served one message at
        // a time; omitting it (the overload above) inherits the global ServiceBusOptions.MaxConcurrentCalls. See
        // AddTopicSubscription for why this parameter is REQUIRED, NON-NULLABLE and not trailing.
        public static ServiceBusOptionsBuilder AddSessionQueueReceiver<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.Interfaces)] TMessage>(this ServiceBusOptionsBuilder builder,
                                                                                 string queueName,
                                                                                 int maxConcurrentCalls,
                                                                                 string errorQueuePath = null,
                                                                                 string description = null,
                                                                                 TransactionMode? transactionMode = null,
                                                                                 int maxReceiveAttempts = 10)
            where TMessage : class, ICommand
            => AddSessionQueueReceiverCore<TMessage>(builder, queueName, maxConcurrentCalls,
                                                     errorQueuePath: errorQueuePath, description: description,
                                                     transactionMode: transactionMode, maxReceiveAttempts: maxReceiveAttempts);

        // The single registration body behind both AddSessionQueueReceiver overloads; nullable maxConcurrentCalls
        // for the same reason as AddTopicSubscriptionCore.
        private static ServiceBusOptionsBuilder AddSessionQueueReceiverCore<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.Interfaces)] TMessage>(ServiceBusOptionsBuilder builder,
                                                                                      string queueName,
                                                                                      int? maxConcurrentCalls,
                                                                                      string errorQueuePath,
                                                                                      string description,
                                                                                      TransactionMode? transactionMode,
                                                                                      int maxReceiveAttempts)
            where TMessage : class, ICommand
        {
            GuardStatedMaxConcurrentCalls(maxConcurrentCalls);
            // The QUEUE is itself the top-level entity Azure Service Bus pins a cross-entity transaction to,
            // and is its own receiver path for the per-receiver session lookup.
            GetOrAddReceiverRegistry(builder.Services).Register(queueName, queueName, transactionMode, requiresSession: true, maxConcurrentCalls: maxConcurrentCalls);
            builder.Services.AddReceiver<TMessage>(queueName, errorQueuePath, description, queueName, transactionMode, ASBMessageContext.InfrastructureType, maxReceiveAttempts: maxReceiveAttempts);
            return builder;
        }

        // A STATED per-receiver MaxConcurrentCalls is validated HERE, at registration, where the call site that
        // stated it is still in view. The INHERITED (null -> global) path is deliberately not validated here:
        // core receiver init remains the single sink for the at-least-1 floor and already fails there by name.
        private static void GuardStatedMaxConcurrentCalls(int? maxConcurrentCalls)
        {
            if (maxConcurrentCalls.HasValue && maxConcurrentCalls.Value < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(maxConcurrentCalls), maxConcurrentCalls.Value,
                    "Azure Service Bus MaxConcurrentCalls must be at least 1.");
            }
        }

        // Resolves the single ServiceBusReceiverRegistry instance shared across all AddQueueReceiver/
        // AddTopicSubscription calls and the shared-client factory, registering it on first use. The instance
        // is captured directly into the singleton descriptor so the same object is both written here (at
        // registration) and read by the client factory (at lazy resolve).
        private static ServiceBusReceiverRegistry GetOrAddReceiverRegistry(IServiceCollection services)
        {
            var existing = services.FirstOrDefault(d => d.ServiceType == typeof(ServiceBusReceiverRegistry));
            if (existing?.ImplementationInstance is ServiceBusReceiverRegistry registry)
            {
                return registry;
            }

            registry = new ServiceBusReceiverRegistry();
            services.AddSingleton(registry);
            return registry;
        }

        // Folds attribute-registered receivers (the core [BrokeredMessageAttribute] assembly scan, which never
        // calls AddQueueReceiver/AddTopicSubscription) into the ASB receiver registry so the cross-entity
        // effective-flag computation and single-top-level-entity guard see them, and stamps each ASB receiver's
        // EFFECTIVE MaxConcurrentCalls (its own stated value, else the global) onto its retained ReceiverOptions.
        //
        // The core IDiscoveredReceiverRegistry retains the LIVE ReceiverOptions instances; it is registered as a
        // singleton ImplementationInstance, so it is read directly off the IServiceCollection here at
        // registration time (no provider build) — the same object the receivers' hosted-service closures
        // captured. Stamping MaxConcurrentCalls on a retained instance is therefore visible when
        // BrokeredMessageReceiver reads ReceiverOptions.MaxConcurrentCalls at init.
        //
        // INVARIANT: a blank/empty ReceiverOptions.InfrastructureType is resolved by the core
        // MessagingInfrastructureProvider to the FIRST-REGISTERED IMessagingInfrastructure (its _default =
        // infrastructures.FirstOrDefault()), NOT unconditionally to ASB. This method runs BEFORE ASB registers
        // its OWN IMessagingInfrastructure descriptor (the AddSingleton<IMessagingInfrastructure> in
        // AddAzureServiceBus, below this call), so ANY IMessagingInfrastructure descriptor already present in
        // `services` at this point belongs to an EARLIER-registered broker. If one exists, that earlier broker —
        // not ASB — is the core's default, so blank-typed receivers are NOT ASB's and must not be claimed.
        // `asbIsDefault` reproduces the core's first-registered-wins resolution BY CONSTRUCTION at ASB's own
        // registration time. ACCEPTED BOUNDARY: a consumer that reorders registrations by adding an
        // IMessagingInfrastructure AFTER AddAzureServiceBus would shift the core default away from ASB; this
        // method only sees the descriptors present when AddAzureServiceBus runs.
        private static void PopulateFromDiscoveredReceivers(IServiceCollection services, ServiceBusReceiverRegistry receiverRegistry, ServiceBusOptions options)
        {
            var discoveredRegistry = services
                .FirstOrDefault(d => d.ServiceType == typeof(IDiscoveredReceiverRegistry))?
                .ImplementationInstance as IDiscoveredReceiverRegistry;
            if (discoveredRegistry is null)
            {
                return;
            }

            var asbIsDefault = !services.Any(d => d.ServiceType == typeof(IMessagingInfrastructure));

            foreach (var receiverOptions in discoveredRegistry.DiscoveredReceivers)
            {
                if (!IsAzureServiceBusReceiver(receiverOptions.InfrastructureType, asbIsDefault))
                {
                    continue;
                }

                // (MaxConcurrentCalls) Stamp the EFFECTIVE value onto the retained live instance, before any
                // hosted-service pumps. Visible at receiver init via ReceiverOptions.MaxConcurrentCalls.
                //
                // PRECEDENCE — SPECIFICITY BEATS SOURCE (ADR-0014): the value a receiver STATED on its own
                // registration wins over the global value, whatever source either one came from. A per-receiver
                // value set fluently beats a global bound from configuration, and a per-receiver value bound from
                // configuration beats a global set fluently. This is a DIFFERENT axis from the module's
                // fluent-beats-configuration rule, which resolves two SOURCES for ONE value; this resolves two
                // SCOPES. Both apply: each scope is resolved fluent-first, then the narrower scope wins. The
                // stated values were recorded on receiverRegistry by the Add*Receiver/Add*Subscription overloads
                // during the options delegate, which runs BEFORE this method, so the lookup is populated here.
                //
                // Session mode does NOT change the stamp: in session mode MaxConcurrentCalls means CONCURRENT
                // SESSIONS (ADR-0014), and each multiplexed single-session child still serves one message at a
                // time, so a session receiver takes the same effective value a non-session one would. Range
                // validation of the INHERITED global stays with core receiver init, the single sink for the
                // at-least-1 floor; a STATED per-receiver value is rejected at registration instead.
                receiverOptions.MaxConcurrentCalls =
                    receiverRegistry.StatedMaxConcurrentCalls(receiverOptions.MessageReceiverPath, receiverOptions.SendingPath)
                    ?? options.MaxConcurrentCalls;

                // (F3) Infer the ASB top-level entity (queue vs topic) using the same SendingPath/ReceiverPath
                // convention as AzureServiceBusEntityPathBuilder: a queue receiver has SendingPath empty or equal
                // to its receiver path (top-level = receiver path); a topic subscription has a distinct
                // SendingPath that is the topic (top-level = SendingPath). Register with per-call transactionMode
                // null so it inherits the global mode in AnyRequiresCrossEntityTransactions, matching how the
                // inline AddQueueReceiver/AddTopicSubscription guard treats no-per-call-mode receivers. The ASB
                // registry de-dups top-level entities case-insensitively (DistinctTopLevelEntities), so a receiver
                // registered BOTH via attribute and explicit AddQueueReceiver/AddTopicSubscription is not
                // double-counted as a distinct top-level entity.
                var topLevelEntity = InferTopLevelEntity(receiverOptions.SendingPath, receiverOptions.MessageReceiverPath);
                receiverRegistry.Register(topLevelEntity, receiverOptions.MessageReceiverPath, receiverOptions.TransactionMode);
            }
        }

        // An ASB receiver is one EXPLICITLY typed to ASB (always claimed) OR one left on the default
        // infrastructure (blank/empty InfrastructureType) ONLY WHEN ASB is the core's resolved default. The core
        // MessagingInfrastructureProvider resolves a blank InfrastructureType to the FIRST-REGISTERED
        // IMessagingInfrastructure, so a blank-typed receiver is ASB's only when no earlier broker registered its
        // own infrastructure first (asbIsDefault == true). When an earlier broker is the default, blank-typed
        // receivers belong to it and are excluded here, matching the runtime's attribution. Receivers typed to a
        // DIFFERENT non-ASB infrastructure are always excluded.
        private static bool IsAzureServiceBusReceiver(string infrastructureType, bool asbIsDefault)
            => (asbIsDefault && string.IsNullOrWhiteSpace(infrastructureType))
            || string.Equals(infrastructureType, ASBMessageContext.InfrastructureType, StringComparison.Ordinal);

        // Mirrors AzureServiceBusEntityPathBuilder's queue-vs-subscription inference: a queue receiver's
        // sending path is empty or equals its receiver path (the queue IS the top-level entity); a topic
        // subscription's sending path is the distinct topic (the TOPIC is the top-level entity).
        private static string InferTopLevelEntity(string sendingPath, string messageReceiverPath)
        {
            if (string.IsNullOrWhiteSpace(sendingPath) || string.Equals(sendingPath, messageReceiverPath, StringComparison.Ordinal))
            {
                return messageReceiverPath;
            }

            return sendingPath;
        }
    }
}
