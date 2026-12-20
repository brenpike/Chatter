using Chatter.Aot.Smoke.Tests.Fakes;
using Chatter.CQRS.Queries;
using Microsoft.Extensions.DependencyInjection;

namespace Chatter.Aot.Smoke.Tests;

public class QueryDispatcherTests
{
    [Fact]
    public async Task NonGenericQueryOverload_UnderNativeAot_DispatchesAHandlerAddedWithAddQueryHandler()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddQueryHandler<ExplicitPingQuery, string, ExplicitPingQueryHandler>();
        services.AddInMemoryQueryDispatcher();

        using var provider = services.BuildServiceProvider();
        var dispatcher = provider.GetRequiredService<IQueryDispatcher>();
        IQuery<string> query = new ExplicitPingQuery();

        var result = await dispatcher.Query(query);

        Assert.Equal("pong", result);
    }

    [Fact]
    public async Task NonGenericQueryOverload_UnderNativeAot_ThrowsActionableErrorForAnUnseededQuery()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped<IQueryHandler<UnseededPingQuery, string>, UnseededPingQueryHandler<int>>();
        services.AddInMemoryQueryDispatcher();

        using var provider = services.BuildServiceProvider();
        IQuery<string> query = new UnseededPingQuery();

        string? result = null;
        InvalidOperationException? ex = null;
        try
        {
            result = await provider.GetRequiredService<IQueryDispatcher>().Query(query);
        }
        catch (InvalidOperationException e)
        {
            ex = e;
        }

        Assert.Null(result);
        Assert.NotNull(ex);
        Assert.Contains("AddQueryHandler", ex.Message);
    }

    public sealed class UnseededPingQuery : IQuery<string> { }

    // Generic so the source-generated registration, which seeds the process-wide invoker cache, skips it.
    public sealed class UnseededPingQueryHandler<TUnused> : IQueryHandler<UnseededPingQuery, string>
    {
        public Task<string> Handle(UnseededPingQuery query, Chatter.CQRS.Context.IQueryHandlerContext context) => Task.FromResult("pong");
    }
}
