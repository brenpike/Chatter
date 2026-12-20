using Chatter.CQRS;
using Chatter.CQRS.Commands;
using Chatter.CQRS.Context;
using Chatter.CQRS.Pipeline;
using Chatter.CQRS.Queries;
using Chatter.MessageBrokers.Routing.Slips;

namespace Chatter.Samples.RabbitMq.Aot;

public sealed class Signals
{
    public readonly TaskCompletionSource<string> Ping = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public readonly TaskCompletionSource Billing = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public readonly TaskCompletionSource Warehouse = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public readonly TaskCompletionSource ShipmentDone = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public int ShipmentSteps;
    public int PoisonAttempts;
}

public sealed class PingSentHandler(Signals signals) : IMessageHandler<PingSent>
{
    public Task Handle(PingSent message, IMessageHandlerContext context)
    {
        Console.WriteLine($"[command] PingSent: payload={message.Payload}");
        signals.Ping.TrySetResult(message.Payload);
        return Task.CompletedTask;
    }
}

// Two handlers for one event: both run for each delivery.
public sealed class BillingHandler(Signals signals) : IMessageHandler<OrderPlaced>
{
    public Task Handle(OrderPlaced message, IMessageHandlerContext context)
    {
        Console.WriteLine($"[event] billing saw OrderPlaced {message.OrderId}");
        signals.Billing.TrySetResult();
        return Task.CompletedTask;
    }
}

public sealed class WarehouseHandler(Signals signals) : IMessageHandler<OrderPlaced>
{
    public Task Handle(OrderPlaced message, IMessageHandlerContext context)
    {
        Console.WriteLine($"[event] warehouse saw OrderPlaced {message.OrderId}");
        signals.Warehouse.TrySetResult();
        return Task.CompletedTask;
    }
}

// Runs once per routing-slip step. RoutingSlipBehavior forwards the command to the next step.
public sealed class PackShipmentHandler(Signals signals) : IMessageHandler<PackShipment>
{
    public Task Handle(PackShipment message, IMessageHandlerContext context)
    {
        var step = Interlocked.Increment(ref signals.ShipmentSteps);
        context.TryGetRoutingSlip(out var slip);
        Console.WriteLine($"[slip] step {step} for {message.OrderId}, remaining={slip?.Route.Count ?? 0}");
        if (slip?.Route.Count is null or 0)
        {
            signals.ShipmentDone.TrySetResult();
        }
        return Task.CompletedTask;
    }
}

public sealed class PoisonPillHandler(Signals signals) : IMessageHandler<PoisonPill>
{
    public Task Handle(PoisonPill message, IMessageHandlerContext context)
    {
        var attempt = Interlocked.Increment(ref signals.PoisonAttempts);
        Console.WriteLine($"[poison] attempt {attempt} fails: {message.Reason}");
        throw new InvalidOperationException(message.Reason);
    }
}

public sealed class GetShipmentStepsHandler(Signals signals) : IQueryHandler<GetShipmentSteps, int>
{
    public Task<int> Handle(GetShipmentSteps message, IQueryHandlerContext context)
        => Task.FromResult(Volatile.Read(ref signals.ShipmentSteps));
}

// A behavior for one command type only, registered with AddCommandBehavior<TCommand, TBehavior>.
public sealed class PingAuditBehavior : ICommandBehavior<PingSent>
{
    public async Task Handle(PingSent message, IMessageHandlerContext messageHandlerContext, CommandHandlerDelegate next)
    {
        Console.WriteLine("[behavior] PingAuditBehavior before");
        await next();
        Console.WriteLine("[behavior] PingAuditBehavior after");
    }
}
