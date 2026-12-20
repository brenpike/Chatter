using System;
using System.Threading;
using System.Threading.Tasks;
using Chatter.CQRS;
using Chatter.Testing.Core.Integration;
using FluentAssertions;
using Xunit;

namespace Chatter.SqlChangeFeed.Tests.Integration
{
    // The non-generic UseChangeFeedSqlMigrationsAsync(Type) overload installs a working change feed, as the generic
    // overload does in ChangeFeedInstallAndNotifyTests: an INSERT reaches the handler through the installed trigger
    // and Service Broker objects.
    [Trait("Category", "Integration")]
    [Collection(SqlChangeFeedCollection.Name)]
    public class ChangeFeedInstallByTypeTests
    {
        private const string TableName = "ChangeFeedInstallByType";

        private readonly SqlChangeFeedFixture _fixture;

        public ChangeFeedInstallByTypeTests(SqlChangeFeedFixture fixture)
            => _fixture = fixture;

        public sealed class InstallByTypeRow : IMessage
        {
            public int Id { get; set; }
            public string Name { get; set; }
            public string Value { get; set; }
        }

        [RequiresDockerFact]
        public async Task TypeOverloadInstallsAChangeFeedThatDeliversInserts()
        {
            var connectionString = _fixture.GetAppConnectionString();
            await ChangeFeedTableProvisioning.CreateTableAsync(connectionString, TableName, CancellationToken.None);

            var harness = ChatterChangeFeedHarness<InstallByTypeRow>.Build(connectionString, SqlChangeFeedFixture.DatabaseName, TableName);
            try
            {
                await harness.RunMigrationsByTypeAsync();
                await harness.StartAsync();

                await ChangeFeedTableProvisioning.InsertRowAsync(connectionString, TableName, 1, "inserted-name", "inserted-value", CancellationToken.None);

                var inserted = await harness.Signals.WaitForHandledAsync<RowInsertedEvent<InstallByTypeRow>>(TimeSpan.FromSeconds(30));
                inserted.Inserted.Id.Should().Be(1);
                inserted.Inserted.Name.Should().Be("inserted-name");
                inserted.Inserted.Value.Should().Be("inserted-value");
            }
            finally
            {
                await harness.DisposeAsync();
                await ChangeFeedTableProvisioning.DropTableAsync(connectionString, TableName, CancellationToken.None);
            }
        }
    }
}
