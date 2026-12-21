using Chatter.CQRS.Commands;
using Chatter.CQRS.Context;
using Chatter.CQRS.DependencyInjection;
using Chatter.CQRS.Pipeline;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Threading.Tasks;
using Xunit;

namespace Chatter.CQRS.Tests.DependencyInjection.UsingServiceCollectionExtensions
{
    public class WhenAddingOpenGenericCommandBehavior
    {
        [Fact]
        public void MustThrowWhenTypeIsNull()
            => FluentActions.Invoking(() => new ServiceCollection().AddOpenGenericCommandBehavior(null)).Should().ThrowExactly<ArgumentNullException>();

        [Fact]
        public void MustThrowWhenClosedGenericIsSupplied()
            => FluentActions.Invoking(() => new ServiceCollection().AddOpenGenericCommandBehavior(typeof(FakeCommandBehavior<FakeCommand>))).Should().ThrowExactly<ArgumentException>();

        [Fact]
        public void MustThrowWhenTypeIsNotICommandBehavior()
            => FluentActions.Invoking(() => new ServiceCollection().AddOpenGenericCommandBehavior(typeof(NotABehavior<>))).Should().ThrowExactly<ArgumentException>();

        [Fact]
        public void MustResolveTheBehaviorForEveryCommand()
        {
            var sc = new ServiceCollection();
            sc.AddOpenGenericCommandBehavior(typeof(FakeCommandBehavior<>));
            using var sp = sc.BuildServiceProvider();

            sp.GetServices<ICommandBehavior<FakeCommand>>().Should().ContainSingle().Which.Should().BeOfType<FakeCommandBehavior<FakeCommand>>();
            sp.GetServices<ICommandBehavior<AnotherFakeCommand>>().Should().ContainSingle().Which.Should().BeOfType<FakeCommandBehavior<AnotherFakeCommand>>();
        }

        [Fact]
        public void MustRegisterOnceWhenCalledTwice()
        {
            var sc = new ServiceCollection();
            sc.AddOpenGenericCommandBehavior(typeof(FakeCommandBehavior<>));
            sc.AddOpenGenericCommandBehavior(typeof(FakeCommandBehavior<>));

            sc.Should().ContainSingle(sd => sd.ImplementationType == typeof(FakeCommandBehavior<>));
        }

        [Fact]
        public void MustReplaceARegistrationMadeByRegisterBehaviorForAllCommands()
        {
            var sc = new ServiceCollection();
            sc.RegisterBehaviorForAllCommands(typeof(FakeCommandBehavior<>));
            sc.AddOpenGenericCommandBehavior(typeof(FakeCommandBehavior<>));

            sc.Should().ContainSingle(sd => sd.ImplementationType == typeof(FakeCommandBehavior<>));
        }

        private class FakeCommand : ICommand { }
        private class AnotherFakeCommand : ICommand { }
        private class NotABehavior<TMessage> { }
        private class FakeCommandBehavior<TMessage> : ICommandBehavior<TMessage> where TMessage : ICommand
        {
            public Task Handle(TMessage message, IMessageHandlerContext messageHandlerContext, CommandHandlerDelegate next) => next();
        }
    }
}
