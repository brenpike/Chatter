using Chatter.CQRS.DependencyInjection;
using Chatter.CQRS.Pipeline;
using Chatter.MessageBrokers.Reliability.Outbox;

namespace Chatter.MessageBrokers.AzureServiceBus.Receiving
{
    public static class CommandPipelineBuilderExtensions
    {
        public static CommandPipelineBuilder WithTransactionScopeSupressionBehavior(this CommandPipelineBuilder pipelineBuilder)
        {
            pipelineBuilder.Services.AddOpenGenericCommandBehavior(typeof(TransactionScopeSupressionBehavior<>));

            pipelineBuilder.Services.MoveServiceDescriptorBefore(typeof(TransactionScopeSupressionBehavior<>), typeof(OutboxProcessingBehavior<>));

            return pipelineBuilder;
        }
    }
}
