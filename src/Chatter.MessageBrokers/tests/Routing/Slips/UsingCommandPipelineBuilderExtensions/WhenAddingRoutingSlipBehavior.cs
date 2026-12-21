using Chatter.CQRS.Commands;
using Chatter.CQRS.Context;
using Chatter.CQRS.DependencyInjection;
using Chatter.CQRS.Pipeline;
using Chatter.MessageBrokers.Routing.Slips;
using Chatter.Testing.Core.Creators.Common;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace Chatter.MessageBrokers.Tests.Routing.Slips.UsingCommandPipelineBuilderExtensions
{
    public class WhenAddingRoutingSlipBehavior : Testing.Core.Context
    {
        private ServiceCollection Register(System.Action<CommandPipelineBuilder> pipeline)
        {
            var services = new ServiceCollection();
            services.AddChatterCqrs(Mock.Of<IConfiguration>(), pipeline, b => b.WithExplicitAssemblies(New.Common().Assembly.WithTypes().Creation));
            return services;
        }

        [Fact]
        public void MustRegisterTheOpenGenericBehaviorAsTransient()
        {
            var services = Register(p => p.WithRoutingSlipBehavior());

            services.Should().ContainSingle(sd => sd.ServiceType == typeof(ICommandBehavior<>)
                                                  && sd.ImplementationType == typeof(RoutingSlipBehavior<>)
                                                  && sd.Lifetime == ServiceLifetime.Transient);
        }

        [Fact]
        public void MustKeepOneRegistrationMovedAfterABehaviorAddedInBetween()
        {
            var services = Register(p => p.WithRoutingSlipBehavior()
                                          .WithBehavior(typeof(OtherBehavior<>))
                                          .WithRoutingSlipBehavior());

            services.Where(sd => sd.ServiceType == typeof(ICommandBehavior<>))
                    .Select(sd => sd.ImplementationType)
                    .Should().Equal(typeof(OtherBehavior<>), typeof(RoutingSlipBehavior<>));
        }

        [Fact]
        public void MustResolveTheBehaviorInTheCommandPipeline()
        {
            var services = Register(p => p.WithRoutingSlipBehavior());
            services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));

            using var provider = services.BuildServiceProvider();

            provider.GetServices<ICommandBehavior<SampleCommand>>()
                    .Select(b => b.GetType())
                    .Should().ContainSingle().Which.Should().Be(typeof(RoutingSlipBehavior<SampleCommand>));
        }

        public class SampleCommand : ICommand
        {
        }

        public class OtherBehavior<TCommand> : ICommandBehavior<TCommand> where TCommand : ICommand
        {
            public Task Handle(TCommand message, IMessageHandlerContext messageHandlerContext, CommandHandlerDelegate next) => next();
        }
    }
}
