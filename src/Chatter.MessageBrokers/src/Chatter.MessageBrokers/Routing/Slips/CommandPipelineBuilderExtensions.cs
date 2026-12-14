using Chatter.CQRS.Pipeline;
using Chatter.MessageBrokers.Routing.Slips;
using Chatter.CQRS.DependencyInjection;

namespace Microsoft.Extensions.DependencyInjection
{
    public static class CommandPipelineBuilderExtensions
    {
        /// <summary>
        /// Adds <see cref="RoutingSlipBehavior{TMessage}"/> to the pipeline of every Command.
        /// </summary>
        public static CommandPipelineBuilder WithRoutingSlipBehavior(this CommandPipelineBuilder pipelineBuilder)
        {
            pipelineBuilder.Services.AddOpenGenericCommandBehavior(typeof(RoutingSlipBehavior<>));
            return pipelineBuilder;
        }
    }
}
