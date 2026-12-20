using Chatter.MessageBrokers.Reliability.EntityFramework.Tests.Support;
using Chatter.MessageBrokers.Reliability.Outbox;
using Chatter.Testing.Core.Creators.MessageBrokers;
using FluentAssertions;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Chatter.MessageBrokers.Reliability.EntityFramework.Tests.UsingAotSql
{
    // The suite runs twice in CI: once as is, and once built with -p:ChatterEfRawSql=true, which sets the
    // AotSql switch. This fact proves which path the run took, so the second run cannot pass on LINQ by accident.
    public class WhenSelectingTheQueryPath : Testing.Core.Context
    {
        private sealed class CommandSourceCapture : DbCommandInterceptor
        {
            public List<CommandSource> Sources { get; } = new List<CommandSource>();

            public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
            {
                Sources.Add(eventData.CommandSource);
                return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
            }
        }

        [Fact]
        public async Task MustPollThroughRawSqlOnlyWhenTheSwitchIsSet()
        {
            using var harness = SqliteOutboxContextHarness.Create();
            OutboxMessage message = New.MessageBrokers().OutboxMessage().ThatIsNotProcessed();
            using (var seed = harness.CreateContext())
            {
                seed.Add(message);
                seed.SaveChanges();
            }
            var capture = new CommandSourceCapture();
            using var context = harness.CreateContext(o => o.AddInterceptors(capture));
            var sut = new BrokeredMessageOutbox<SqliteOutboxContext>(context, NullLoggerFactory.Instance);

            var messages = await sut.GetUnprocessedMessagesFromOutbox();

            messages.Select(m => m.MessageId).Should().Equal(message.MessageId);
            var expected = AppContext.TryGetSwitch(AotSql.Switch, out var forced) && forced ? CommandSource.FromSqlQuery : CommandSource.LinqQuery;
            capture.Sources.Should().Equal(expected);
        }
    }
}
