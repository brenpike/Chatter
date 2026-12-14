using Chatter.CQRS;
using Chatter.CQRS.DependencyInjection;
using Chatter.MessageBrokers;
using Chatter.MessageBrokers.Configuration;
using Chatter.MessageBrokers.Exceptions;
using Chatter.MessageBrokers.Receiving;
using Chatter.MessageBrokers.Recovery;
using Chatter.MessageBrokers.Recovery.CircuitBreaker;
using Chatter.MessageBrokers.Recovery.Retry;
using Chatter.MessageBrokers.Reliability;
using Chatter.MessageBrokers.Reliability.Inbox;
using Chatter.MessageBrokers.Reliability.Outbox;
using Chatter.MessageBrokers.Routing;
using Chatter.MessageBrokers.Sending;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Microsoft.Extensions.DependencyInjection
{
    public static class ChatterMessageBrokerExtensions
    {
        /// <summary>
        /// 
        /// </summary>
        /// <param name="services"></param>
        /// <returns></returns>
        public static MessageBrokerOptionsBuilder AddMessageBrokerOptions(this IServiceCollection services, IConfiguration configuration)
            => new MessageBrokerOptionsBuilder(services, configuration);

        /// <summary>
        /// Adds and configured Chatter message broker related capabilities
        /// </summary>
        /// <param name="builder">A <see cref="IChatterBuilder"/> used for registration and setup</param>
        /// <param name="markerTypesForRequiredAssemblies">Marker types whose parent assemblies will be used to find <see cref="IBrokeredMessageReceiver{TMessage}"/> for registration.</param>
        /// <returns>An <see cref="IChatterBuilder"/> used to configure Chatter capabilities</returns>
        [RequiresUnreferencedCode("Scans assemblies via reflection to find and register receivers for BrokeredMessageAttribute-decorated types. Use AddMessageBrokersWithExplicitReceivers with AddReceiver<TMessage> for an AOT-safe, explicit alternative.")]
        [RequiresDynamicCode("Scans assemblies via reflection to find and register receivers for BrokeredMessageAttribute-decorated types. Use AddMessageBrokersWithExplicitReceivers with AddReceiver<TMessage> for an AOT-safe, explicit alternative.")]
        public static IChatterBuilder AddMessageBrokers(this IChatterBuilder builder, params Type[] markerTypesForRequiredAssemblies)
            => AddMessageBrokers(builder, null, markerTypesForRequiredAssemblies);

        /// <summary>
        /// Adds and configured Chatter message broker related capabilities
        /// </summary>
        /// <param name="builder">A <see cref="IChatterBuilder"/> used for registration and setup</param>
        /// <param name="messageBrokerOptionsBuilder">A delegate that uses a <see cref="MessageBrokerOptionsBuilder"/> to construct <see cref="MessageBrokerOptions"/></param>
        /// <param name="markerTypesForRequiredAssemblies">Marker types whose parent assemblies will be used to find <see cref="IBrokeredMessageReceiver{TMessage}"/> for registration. Will override any assemblies located via <see cref="AssemblySourceFilter"/> created during Chatter cqrs configuration.</param>
        /// <returns>An <see cref="IChatterBuilder"/> used to configure Chatter capabilities</returns>
        [RequiresUnreferencedCode("Scans assemblies via reflection to find and register receivers for BrokeredMessageAttribute-decorated types. Use AddMessageBrokersWithExplicitReceivers with AddReceiver<TMessage> for an AOT-safe, explicit alternative.")]
        [RequiresDynamicCode("Scans assemblies via reflection to find and register receivers for BrokeredMessageAttribute-decorated types. Use AddMessageBrokersWithExplicitReceivers with AddReceiver<TMessage> for an AOT-safe, explicit alternative.")]
        public static IChatterBuilder AddMessageBrokers(this IChatterBuilder builder, Action<MessageBrokerOptionsBuilder> messageBrokerOptionsBuilder = null, params Type[] markerTypesForRequiredAssemblies)
            => AddMessageBrokers(builder, messageBrokerOptionsBuilder, b => b.WithMarkerTypes(markerTypesForRequiredAssemblies));

        /// <summary>
        /// Adds and configured Chatter message broker related capabilities
        /// </summary>
        /// <param name="builder">A <see cref="IChatterBuilder"/> used for registration and setup</param>
        /// <param name="messageBrokerOptionsBuilder">A delegate that uses a <see cref="MessageBrokerOptionsBuilder"/> to construct <see cref="MessageBrokerOptions"/></param>
        /// <param name="receiverAssemblies">Assemblies that will be used to find <see cref="IBrokeredMessageReceiver{TMessage}"/> for registration. Will override any assemblies located via <see cref="AssemblySourceFilter"/> created during Chatter cqrs configuration.</param>
        /// <returns>An <see cref="IChatterBuilder"/> used to configure Chatter capabilities</returns>
        [RequiresUnreferencedCode("Scans assemblies via reflection to find and register receivers for BrokeredMessageAttribute-decorated types. Use AddMessageBrokersWithExplicitReceivers with AddReceiver<TMessage> for an AOT-safe, explicit alternative.")]
        [RequiresDynamicCode("Scans assemblies via reflection to find and register receivers for BrokeredMessageAttribute-decorated types. Use AddMessageBrokersWithExplicitReceivers with AddReceiver<TMessage> for an AOT-safe, explicit alternative.")]
        public static IChatterBuilder AddMessageBrokers(this IChatterBuilder builder, Action<MessageBrokerOptionsBuilder> messageBrokerOptionsBuilder = null, params Assembly[] receiverAssemblies)
            => AddMessageBrokers(builder, messageBrokerOptionsBuilder, b => b.WithExplicitAssemblies(receiverAssemblies));

        /// <summary>
        /// Adds and configured Chatter message broker related capabilities
        /// </summary>
        /// <param name="builder">A <see cref="IChatterBuilder"/> used for registration and setup</param>
        /// <param name="receiverNamespaceSelector">A namespace selector used to find assemblies containing types with matching namespaces or assemblies with matching FullName. Supports '*' and '?' wildcard values. Matching assemblies used to find <see cref="IBrokeredMessageReceiver{TMessage}"/> for registration. Will override any assemblies located via <see cref="AssemblySourceFilter"/> created during Chatter cqrs configuration.</param>
        /// <param name="messageBrokerOptionsBuilder">A delegate that uses a <see cref="MessageBrokerOptionsBuilder"/> to construct <see cref="MessageBrokerOptions"/></param>
        /// <returns>An <see cref="IChatterBuilder"/> used to configure Chatter capabilities</returns>
        [RequiresUnreferencedCode("Scans assemblies via reflection to find and register receivers for BrokeredMessageAttribute-decorated types. Use AddMessageBrokersWithExplicitReceivers with AddReceiver<TMessage> for an AOT-safe, explicit alternative.")]
        [RequiresDynamicCode("Scans assemblies via reflection to find and register receivers for BrokeredMessageAttribute-decorated types. Use AddMessageBrokersWithExplicitReceivers with AddReceiver<TMessage> for an AOT-safe, explicit alternative.")]
        public static IChatterBuilder AddMessageBrokers(this IChatterBuilder builder, string receiverNamespaceSelector, Action<MessageBrokerOptionsBuilder> messageBrokerOptionsBuilder = null)
            => AddMessageBrokers(builder, messageBrokerOptionsBuilder, b => b.WithNamespaceSelector(receiverNamespaceSelector));

        /// <summary>
        /// Adds and configured Chatter message broker related capabilities
        /// </summary>
        /// <param name="builder">A <see cref="IChatterBuilder"/> used for registration and setup</param>
        /// <param name="receiverHandlerSourceBuilder">An optional builder used to define an <see cref="AssemblySourceFilter"/>. Assemblies will be used to find <see cref="IBrokeredMessageReceiver{TMessage}"/> for registration. Will override any assemblies located via <see cref="AssemblySourceFilter"/> created during Chatter cqrs configuration.</param>
        /// <param name="optionsBuilder">A delegate that uses a <see cref="MessageBrokerOptionsBuilder"/> to construct <see cref="MessageBrokerOptions"/></param>
        /// <returns>An <see cref="IChatterBuilder"/> used to configure Chatter capabilities</returns>
        [RequiresUnreferencedCode("Scans assemblies via reflection to find and register receivers for BrokeredMessageAttribute-decorated types. Use AddMessageBrokersWithExplicitReceivers with AddReceiver<TMessage> for an AOT-safe, explicit alternative.")]
        [RequiresDynamicCode("Scans assemblies via reflection to find and register receivers for BrokeredMessageAttribute-decorated types. Use AddMessageBrokersWithExplicitReceivers with AddReceiver<TMessage> for an AOT-safe, explicit alternative.")]
        public static IChatterBuilder AddMessageBrokers(this IChatterBuilder builder, Action<MessageBrokerOptionsBuilder> optionsBuilder = null, Action<AssemblySourceFilterBuilder> receiverHandlerSourceBuilder = null)
        {
            var filter = builder.AssemblySourceFilter;
            if (receiverHandlerSourceBuilder != null)
            {
                var filterBuilder = AssemblySourceFilterBuilder.New();
                receiverHandlerSourceBuilder(filterBuilder);
                filter = filterBuilder.Build();
            }
            var assemblies = filter.Apply();

            builder.AddCoreMessageBrokerServices(optionsBuilder);

            builder.AddAllReceivers(assemblies);

            return builder;
        }

        /// <summary>
        /// Adds Chatter message broker capabilities without scanning assemblies for receivers. Receivers must be
        /// registered explicitly via <see cref="AddReceiver{TMessage}(IServiceCollection, string, string, string, string, TransactionMode?, string, string, int)"/>
        /// or its <see cref="MessageBrokerOptionsBuilder"/> overload.
        /// </summary>
        /// <param name="builder">A <see cref="IChatterBuilder"/> used for registration and setup</param>
        /// <param name="optionsBuilder">A delegate that uses a <see cref="MessageBrokerOptionsBuilder"/> to construct <see cref="MessageBrokerOptions"/></param>
        /// <returns>An <see cref="IChatterBuilder"/> used to configure Chatter capabilities</returns>
        public static IChatterBuilder AddMessageBrokersWithExplicitReceivers(this IChatterBuilder builder, Action<MessageBrokerOptionsBuilder> optionsBuilder = null)
            => builder.AddCoreMessageBrokerServices(optionsBuilder);

        internal static IChatterBuilder AddCoreMessageBrokerServices(this IChatterBuilder builder, Action<MessageBrokerOptionsBuilder> optionsBuilder)
        {
            var messageBrokerOptionsBuilder = builder.Services.AddMessageBrokerOptions(builder.Configuration);
            optionsBuilder?.Invoke(messageBrokerOptionsBuilder);
            MessageBrokerOptions options = messageBrokerOptionsBuilder.Build();

            builder.Services.AddSingleton<IMessagingInfrastructureProvider, MessagingInfrastructureProvider>();

            builder.Services.Replace<IExternalDispatcher, BrokeredMessageDispatcher>(ServiceLifetime.Scoped);
            builder.Services.AddScoped<IBrokeredMessageReceiverFactory, BrokeredMessageReceiverFactory>();
            builder.Services.AddScoped<IBrokeredMessageDispatcher, BrokeredMessageDispatcher>();
            builder.Services.AddIfNotRegistered<IBrokeredMessagePathBuilder, DefaultBrokeredMessagePathBuilder>(ServiceLifetime.Scoped);
            builder.Services.AddIfNotRegistered<IBrokeredMessageAttributeDetailProvider, BrokeredMessageAttributeProvider>(ServiceLifetime.Scoped);

            builder.Services.AddIfNotRegistered<ICircuitBreaker, CircuitBreaker>(ServiceLifetime.Scoped);
            builder.Services.AddIfNotRegistered<ICircuitBreakerStateStore, InMemoryCircuitBreakerStateStore>(ServiceLifetime.Scoped);

            builder.Services.AddIfNotRegistered<IMaxReceivesExceededAction, ErrorQueueDispatcher>(ServiceLifetime.Scoped);
            builder.Services.AddIfNotRegistered<IRetryDelayStrategy, NoDelayRetry>(ServiceLifetime.Scoped);
            builder.Services.AddIfNotRegistered<ICriticalFailureNotifier, CriticalFailureEventDispatcher>(ServiceLifetime.Scoped);

            builder.Services.AddIfNotRegistered<IMessageIdGenerator, GuidIdGenerator>(ServiceLifetime.Scoped);

            builder.Services.AddScoped<IForwardMessages, ForwardingRouter>();
            builder.Services.AddScoped<IReplyRouter, ReplyRouter>();

            builder.Services.AddScoped<IOutboxProcessor, OutboxProcessor>();
            // Cast-at-consumption: IPollableOutboxStore and IInboxDeduplicator are NOT registered as
            // independent DI services. Poll consumers obtain the pollable/dedup facet by casting the single
            // resolved IBrokeredMessageOutbox / IBrokeredMessageInbox at the consumption site (precedent:
            // OutboxProcessor's IUnitOfWork cast). A custom store lacking the required facet throws
            // InvalidCastException loudly at the poll site. Split-store is impossible by construction.
            // The SHIPPED in-memory defaults below are process-lifetime (IProcessLifetimeStore): their dictionaries
            // are the process's only copy of the outbox rows and the received ids, while every consumer opens a fresh
            // scope per operation. A CUSTOM primary registered before this call keeps its own lifetime — the presence
            // gate inside AddProcessLifetimeDefault leaves it untouched — because a provider store keeps its state
            // outside the instance and is correctly per-operation.
            builder.Services.AddProcessLifetimeDefault<IBrokeredMessageOutbox, InMemoryBrokeredMessageOutbox>();
            builder.Services.AddProcessLifetimeDefault<IBrokeredMessageInbox, InMemoryBrokeredMessageInbox>();
            builder.Services.AddSingleton<IRetryExceptionPredicatesProvider, DefaultRetryExceptionPredicatesProvider>();
            builder.Services.AddSingleton<IRetryExceptionEvaluator, RetryExceptionEvaluator>();
            builder.Services.AddSingleton<ICircuitBreakerExceptionEvaluator, CircuitBreakerExceptionEvaluator>();
            builder.Services.AddSingleton<ICircuitBreakerExceptionPredicatesProvider, DefaultCircuitBreakerExceptionPredicatesProvider>();
            builder.Services.AddScoped<IRetryStrategy, RetryStrategy>();
            builder.Services.AddScoped<IRecoveryStrategy, RetryWithCircuitBreakerStrategy>();
            builder.Services.AddScoped<IReceivedMessageDispatcher, ScopedReceivedMessageDispatcher>();

            if (options?.Reliability?.EnableOutboxPollingProcessor ?? false)
            {
                builder.Services.AddHostedService<BrokeredMessageOutboxProcessor>();
            }

            if (options?.Reliability?.RouteMessagesToOutbox ?? false)
            {
                builder.Services.AddIfNotRegistered<IRouteBrokeredMessages, OutboxBrokeredMessageRouter>(ServiceLifetime.Scoped);
            }
            else
            {
                builder.Services.AddIfNotRegistered<IRouteBrokeredMessages, BrokeredMessageRouter>(ServiceLifetime.Scoped);
            }

            builder.Services.AddSingleton<IBodyConverterFactory, BodyConverterFactory>();
            builder.Services.AddSingleton<IBrokeredMessageBodyConverter, TextPlainBodyConverter>();
            builder.Services.AddSingleton<IBrokeredMessageBodyConverter, JsonBodyConverter>();

            // Under Native AOT a body type is serializable only when a consumer-added JsonSerializerContext declares
            // it, so a host that never called WithAotJsonSerialization fails at start rather than on first delivery.
            if (!JsonSerializer.IsReflectionEnabledByDefault)
            {
                builder.Services.AddHostedService<AotJsonSerializationStartupGuard>();
            }

            return builder;
        }

        /// <summary>
        /// Adds the source-generated type metadata in <paramref name="consumerJsonContext"/> to Chatter's serializer,
        /// for use when reflection-based serialization is disabled, as it is under Native AOT. Declare every message
        /// body type the host sends or receives on that context. With reflection enabled the call has no effect on
        /// serialization.
        /// </summary>
        /// <param name="builder">A <see cref="IChatterBuilder"/> used for registration and setup</param>
        /// <param name="consumerJsonContext">A source-generated <see cref="JsonSerializerContext"/> covering the host's message body types.</param>
        /// <returns>An <see cref="IChatterBuilder"/> used to configure Chatter capabilities</returns>
        public static IChatterBuilder WithAotJsonSerialization(this IChatterBuilder builder, JsonSerializerContext consumerJsonContext)
        {
            ChatterJson.AddTypeInfoResolver(consumerJsonContext);
            return builder;
        }

        /// <summary>
        /// Attempts to get a <see cref="BrokeredMessageAttribute"/> from a class.
        /// </summary>
        /// <param name="memberInfo">A class decorated with <see cref="BrokeredMessageAttribute"/>.</param>
        /// <returns>The <see cref="BrokeredMessageAttribute"/> if it exists; null otherwise./></returns>
        /// <remarks>
        /// This method does not throw an exception if the supplied <code>memberInfo</code> is not decorated with a <see cref="BrokeredMessageAttribute"/> and instead returns null.
        /// </remarks>
        public static BrokeredMessageAttribute TryGetBrokeredMessageAttribute(this MemberInfo memberInfo)
            => (BrokeredMessageAttribute)memberInfo.GetCustomAttribute(typeof(BrokeredMessageAttribute));

        /// <summary>
        /// Gets a <see cref="BrokeredMessageAttribute"/> from a class.
        /// </summary>
        /// <param name="memberInfo">A class decorated with <see cref="BrokeredMessageAttribute"/>.</param>
        /// <returns>The <see cref="BrokeredMessageAttribute"/>.</returns>
        /// <exception cref="BrokeredMessageAttributeNotFoundException"><code>memberInfo</code> is not decorated with <see cref="BrokeredMessageAttribute"/>.</exception>
        /// <remarks>
        /// This method throws a <see cref="BrokeredMessageAttributeNotFoundException"/> if the supplied memberInfo is not decorated with a <see cref="BrokeredMessageAttribute"/>.
        /// </remarks>
        public static BrokeredMessageAttribute GetBrokeredMessageAttribute(this MemberInfo memberInfo)
            => memberInfo.TryGetBrokeredMessageAttribute()
            ?? throw new BrokeredMessageAttributeNotFoundException(memberInfo);

        /// <summary>
        /// Finds all class in all assemblies within the current app domain that are decorated with <see cref="BrokeredMessageAttribute"/> and have a non-null <see cref="BrokeredMessageAttribute.ReceiverName"/>.
        /// </summary>
        /// <returns>A read only list of classes that are decorated with <see cref="BrokeredMessageAttribute"/> and implement <see cref="IMessage"/>.</returns>
        [RequiresUnreferencedCode("Scans assemblies for types decorated with BrokeredMessageAttribute.")]
        private static IReadOnlyList<Type> FindBrokeredMessagesWithReceiversInAssembliesByType(IEnumerable<Assembly> assemblies)
            => assemblies.SelectMany(assemblies => assemblies.GetTypes()
                         .Where(type => type.GetInterfaces()
                             .Any(i => i == typeof(IMessage)))
                         .Where(type => type.IsDefined(typeof(BrokeredMessageAttribute), false))
                         .Where(type => type.TryGetBrokeredMessageAttribute()?.ReceiverName != null)
                    ).ToList();

        public static MessageBrokerOptionsBuilder AddReceiver<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.Interfaces)] TMessage>(this MessageBrokerOptionsBuilder builder,
                                                                        string receiverPath,
                                                                        string errorQueuePath = null,
                                                                        string description = null,
                                                                        string senderPath = null,
                                                                        TransactionMode? transactionMode = null,
                                                                        string infrastructureType = "",
                                                                        string deadletterQueuePath = null,
                                                                        int maxReceiveAttempts = 10)
            where TMessage : class, IMessage
        {
            builder.Services.AddReceiver<TMessage>(receiverPath, errorQueuePath, description, senderPath, transactionMode, infrastructureType, deadletterQueuePath, maxReceiveAttempts);
            return builder;
        }

        /// <summary>
        /// Scans all assemblies for classes decorated with <see cref="BrokeredMessageAttribute"/> and have a non-null <see cref="BrokeredMessageAttribute.ReceiverName"/>. Registers:
        /// </summary>
        /// <param name="builder">The singleton <see cref="ChatterBuilder"/> instance used for registration.</param>
        /// <returns>The singleton <see cref="IChatterBuilder"/> instance.</returns>
        [RequiresUnreferencedCode("Scans assemblies for BrokeredMessageAttribute-decorated types and registers their receivers via reflection. Use AddReceiver<TMessage> for an AOT-safe, explicit alternative, or call Chatter.MessageBrokers.SourceGenerated.GeneratedReceiverRegistration.RegisterAll(services) for an AOT-safe, source-generated one — referencing Chatter.CQRS already includes the generator, no extra package needed.")]
        [RequiresDynamicCode("Scans assemblies for BrokeredMessageAttribute-decorated types and registers their receivers via reflection. Use AddReceiver<TMessage> for an AOT-safe, explicit alternative, or call Chatter.MessageBrokers.SourceGenerated.GeneratedReceiverRegistration.RegisterAll(services) for an AOT-safe, source-generated one — referencing Chatter.CQRS already includes the generator, no extra package needed.")]
        private static IChatterBuilder AddAllReceivers(this IChatterBuilder builder, IEnumerable<Assembly> assemblies)
        {
            var messages = FindBrokeredMessagesWithReceiversInAssembliesByType(assemblies);
            foreach (var receiverType in GetAllReceiverTypes(messages))
            {
                builder.Services.AddReceiverImpl(receiverType.Item2, receiverType.Item1);
            }
            return builder;
        }

        public static IServiceCollection AddReceiver<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.Interfaces)] TMessage>(this IServiceCollection services,
                                                               string receiverPath,
                                                               string errorQueuePath = null,
                                                               string description = null,
                                                               string senderPath = null,
                                                               TransactionMode? transactionMode = null,
                                                               string infrastructureType = "",
                                                               string deadletterQueuePath = null,
                                                               int maxReceiveAttempts = 10)
            where TMessage : class, IMessage
        {
            var messageType = typeof(TMessage);
            var attr = messageType.TryGetBrokeredMessageAttribute();

            if (attr != null)
            {
                throw new InvalidOperationException($"Receiver for {messageType.Name} has already been registered via {nameof(BrokeredMessageAttribute)}");
            }

            var options = new ReceiverOptions()
            {
                SendingPath = senderPath,
                MessageReceiverPath = receiverPath,
                ErrorQueuePath = errorQueuePath,
                Description = description,
                TransactionMode = transactionMode,
                InfrastructureType = infrastructureType,
                DeadLetterQueuePath = deadletterQueuePath,
                MaxReceiveAttempts = maxReceiveAttempts
            };

            services.AddReceiverImpl<TMessage>(options);
            return services;
        }

        [RequiresUnreferencedCode("Registers the receiver's implementation types via reflection. Use the AddReceiver<TMessage> overload for an AOT-safe, closed-generic alternative.")]
        [RequiresDynamicCode("Registers the receiver's implementation types via reflection. Use the AddReceiver<TMessage> overload for an AOT-safe, closed-generic alternative.")]
        private static void AddReceiverImpl(this IServiceCollection services, ReceiverOptions options, Type closedBrokeredMessageReceiverInterface, Type closedConcreteBrokeredMessageReceiver, Type closedConcreteReceiverBackgroundService)
        {
            // Retain the LIVE options instance — the SAME one captured into the hosted-service closure below —
            // in the infrastructure-agnostic registry. Both registration routes (the [BrokeredMessageAttribute]
            // assembly scan via GetAllReceiverTypes and the explicit AddReceiver<TMessage> overload) converge
            // here, so retaining at this single seam covers both. An infrastructure package can read these
            // options post-build and mutate a retained instance (e.g. stamp an infrastructure-resolved value)
            // such that the mutation is visible when the receiver reads its options at init.
            GetOrAddDiscoveredReceiverRegistry(services).Register(options);

            services.AddScoped(closedBrokeredMessageReceiverInterface, closedConcreteBrokeredMessageReceiver);
            // INVARIANT: this delegate opens NO scope. A registration factory must never open a DI scope whose resolved
            // graph escapes the factory delegate — the scope, and every scoped member of the graph, would be disposed
            // as the factory returns while the singleton it built keeps the already-disposed graph for the process
            // lifetime. The scope belongs to the component whose lifetime bounds that graph, so the hosted background
            // service is handed the scope FACTORY and creates and disposes its own scope.
            services.AddSingleton(typeof(IHostedService), sp =>
                Activator.CreateInstance(closedConcreteReceiverBackgroundService, options, sp.GetRequiredService<IServiceScopeFactory>()));
        }

        // Resolves the single DiscoveredReceiverRegistry instance shared across all receiver registrations,
        // registering it on first use. The instance is captured directly into the singleton descriptor so the
        // same object is both written here (at registration) and resolved from DI by infrastructure packages
        // (post-build) — mirroring how each receiver's live ReceiverOptions is retained here and read at init.
        private static IDiscoveredReceiverRegistry GetOrAddDiscoveredReceiverRegistry(IServiceCollection services)
        {
            var existing = services.FirstOrDefault(d => d.ServiceType == typeof(IDiscoveredReceiverRegistry));
            if (existing?.ImplementationInstance is IDiscoveredReceiverRegistry registry)
            {
                return registry;
            }

            registry = new DiscoveredReceiverRegistry();
            services.AddSingleton(registry);
            return registry;
        }

        [RequiresUnreferencedCode("Resolves the receiver's implementation types via reflection. Use the AddReceiver<TMessage> overload for an AOT-safe, closed-generic alternative.")]
        [RequiresDynamicCode("Resolves the receiver's implementation types via MakeGenericType. Use the AddReceiver<TMessage> overload for an AOT-safe, closed-generic alternative.")]
        private static void AddReceiverImpl(this IServiceCollection services, Type messageTypeToReceive, ReceiverOptions options)
        {
            var closedBrokeredMessageReceiverInterface = typeof(IBrokeredMessageReceiver<>).MakeGenericType(messageTypeToReceive);
            var closedConcreteBrokeredMessageReceiver = typeof(BrokeredMessageReceiver<>).MakeGenericType(messageTypeToReceive);
            var closedConcreteReceiverBackgroundService = typeof(BrokeredMessageReceiverBackgroundService<>).MakeGenericType(messageTypeToReceive);
            services.AddReceiverImpl(options, closedBrokeredMessageReceiverInterface, closedConcreteBrokeredMessageReceiver, closedConcreteReceiverBackgroundService);
        }

        // The closed-generic twin of the Type-based AddReceiverImpl: same registrations, no runtime type construction.
        private static void AddReceiverImpl<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.Interfaces)] TMessage>(this IServiceCollection services, ReceiverOptions options)
            where TMessage : class, IMessage
        {
            GetOrAddDiscoveredReceiverRegistry(services).Register(options);

            services.AddScoped<IBrokeredMessageReceiver<TMessage>, BrokeredMessageReceiver<TMessage>>();
            // INVARIANT: opens no scope, as the Type-based AddReceiverImpl above. No test pins it for this overload.
            services.AddSingleton<IHostedService>(sp =>
                new BrokeredMessageReceiverBackgroundService<TMessage>(options, sp.GetRequiredService<IServiceScopeFactory>()));
        }

        // AOT-safe, attribute-driven registration seam: AddReceiver<TMessage>(string,...) guards against
        // TMessage carrying BrokeredMessageAttribute (to catch an accidental double-registration on the
        // manual path), so it cannot be used here. This overload is for a caller that already has the
        // options — a BrokeredMessageAttribute's values resolved at compile time by
        // Chatter.SourceGenerators, or supplied directly — and intentionally bypasses that guard.
        public static IServiceCollection AddReceiver<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.Interfaces)] TMessage>(this IServiceCollection services, ReceiverOptions options)
            where TMessage : class, IMessage
        {
            services.AddReceiverImpl<TMessage>(options);
            return services;
        }

        [RequiresUnreferencedCode("Calls Type.GetInterfaces() on types discovered via assembly scan.")]
        private static IEnumerable<(ReceiverOptions, Type)> GetAllReceiverTypes(IReadOnlyList<Type> messages)
        {
            foreach (var messageType in messages)
            {
                var messageTypeInterfaces = messageType.GetInterfaces();
                if (!messageTypeInterfaces.Contains(typeof(IMessage)))
                {
                    continue;
                }

                var attr = messageType.TryGetBrokeredMessageAttribute();

                if (attr == null)
                {
                    throw new ArgumentException($"Unable to start receiving messages. {messageType.Name} is not decorated with a { nameof(BrokeredMessageAttribute)}.");
                }

                var options = new ReceiverOptions()
                {
                    MessageReceiverPath = attr.ReceiverName,
                    ErrorQueuePath = attr.ErrorQueueName,
                    Description = attr.MessageDescription,
                    TransactionMode = null,
                    SendingPath = attr.SendingPath,
                    InfrastructureType = attr.InfrastructureType,
                    DeadLetterQueuePath = attr.DeadletterQueueName
                };

                yield return (options, messageType);
            }
        }
    }
}
