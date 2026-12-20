using Chatter.MessageBrokers.Reliability.Inbox;
using Chatter.MessageBrokers.Reliability.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;
using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace Chatter.MessageBrokers.Reliability.EntityFramework
{
    /// <summary>
    /// Under Native AOT, EF Core runs a LINQ query only when the application's publish precompiled it, and a publish
    /// cannot precompile a query that is inside this library. So under Native AOT the Inbox, the Outbox and the
    /// retention purge send SQL that is built from the application's model and run through EF Core's raw SQL path,
    /// in the current transaction. Under the JIT they keep their LINQ queries.
    /// </summary>
    internal sealed class AotSql
    {
        /// <summary>Forces the raw SQL path under the JIT too. Tests set it to run the whole suite through this path.</summary>
        internal const string Switch = "Chatter.MessageBrokers.Reliability.EntityFramework.UseRawSql";

        /// <summary>The members EF Core requires on an entity type, as on <see cref="DbContext.Set{TEntity}()"/>.</summary>
        internal const DynamicallyAccessedMemberTypes EntityMembers = DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.NonPublicConstructors
                                                                    | DynamicallyAccessedMemberTypes.PublicFields | DynamicallyAccessedMemberTypes.NonPublicFields
                                                                    | DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.NonPublicProperties
                                                                    | DynamicallyAccessedMemberTypes.Interfaces;

        private readonly DbContext _context;
        private readonly IEntityType _entity;
        private readonly StoreObjectIdentifier _table;
        private readonly ISqlGenerationHelper _sql;
        private readonly List<object> _parameters = new List<object>();
        private DbCommand _parameterFactory;

        internal static bool IsUsed(DbContext context)
            => context.Database.IsRelational()
               && (!RuntimeFeature.IsDynamicCodeSupported || (AppContext.TryGetSwitch(Switch, out var forced) && forced));

        internal AotSql(DbContext context, [DynamicallyAccessedMembers(EntityMembers)] Type entityType)
        {
            _context = context;
            _entity = context.Model.FindEntityType(entityType)
                      ?? throw new InvalidOperationException($"The entity type '{entityType.Name}' is not mapped in '{context.GetType().Name}'.");
            _table = StoreObjectIdentifier.Table(_entity.GetTableName(), _entity.GetSchema());
            _sql = context.GetService<ISqlGenerationHelper>();
        }

        internal string Table => _sql.DelimitIdentifier(_table.Name, _table.Schema);

        internal string Column(string property) => _sql.DelimitIdentifier(Property(property).GetColumnName(_table));

        /// <summary>Adds a parameter typed by the property's mapping, so a value converter applies, and returns its placeholder.</summary>
        internal string Parameter(string property, object value)
        {
            var name = "p" + _parameters.Count;
            _parameterFactory ??= _context.Database.GetDbConnection().CreateCommand();
            _parameters.Add(Property(property).GetRelationalTypeMapping().CreateParameter(_parameterFactory, _sql.GenerateParameterName(name), value));
            return _sql.GenerateParameterNamePlaceholder(name);
        }

        // ponytail: SQL Server takes TOP, every other provider LIMIT. A provider with neither (Oracle) needs its own case.
        internal string Top(int? rows) => rows is int n && IsSqlServer ? $"TOP ({n}) " : "";

        internal string Limit(int? rows) => rows is int n && !IsSqlServer ? $" LIMIT {n}" : "";

        private bool IsSqlServer => _context.Database.ProviderName == "Microsoft.EntityFrameworkCore.SqlServer";

        internal Task<int> ExecuteAsync(string sql, CancellationToken cancellationToken)
            => _context.Database.CreateExecutionStrategy().ExecuteAsync(
                (sql, _parameters),
                (_, state, token) => _context.Database.ExecuteSqlRawAsync(state.sql, state._parameters, token),
                null,
                cancellationToken);

        /// <summary>Deletes the first <paramref name="rows"/> rows in <paramref name="orderBy"/> order that match <paramref name="where"/>, in one statement.</summary>
        internal Task<int> DeleteFirstAsync(string where, string orderBy, int rows, CancellationToken cancellationToken)
        {
            var key = Column(KeyProperty);
            // The derived table lets MySQL take a LIMIT inside IN, and lets it delete from the table the subquery reads.
            return ExecuteAsync($"DELETE FROM {Table} WHERE {key} IN (SELECT {key} FROM (SELECT {Top(rows)}{key} FROM {Table} WHERE {where} ORDER BY {orderBy}{Limit(rows)}) AS {_sql.DelimitIdentifier("chunk")})",
                                cancellationToken);
        }

        /// <summary>Reads every mapped property of each row, keyed by property name.</summary>
        internal Task<List<Dictionary<string, object>>> QueryAsync(string whereOrderBy, int? rows, CancellationToken cancellationToken)
        {
            var properties = new List<IProperty>(_entity.GetProperties());
            var columns = string.Join(", ", properties.ConvertAll(p => _sql.DelimitIdentifier(p.GetColumnName(_table))));
            var sql = $"SELECT {Top(rows)}{columns} FROM {Table} {whereOrderBy}{Limit(rows)}";

            return _context.Database.CreateExecutionStrategy().ExecuteAsync(
                sql,
                async (_, text, token) =>
                {
                    var command = _context.GetService<IRawSqlCommandBuilder>().Build(text, _parameters, _context.Model);
                    var parameterObject = new RelationalCommandParameterObject(_context.GetService<IRelationalConnection>(),
                                                                               command.ParameterValues,
                                                                               null,
                                                                               _context,
                                                                               _context.GetService<IRelationalCommandDiagnosticsLogger>(),
                                                                               CommandSource.FromSqlQuery);

                    var result = new List<Dictionary<string, object>>();
                    var reader = await command.RelationalCommand.ExecuteReaderAsync(parameterObject, token).ConfigureAwait(false);
                    await using (reader.ConfigureAwait(false))
                    {
                        while (await reader.ReadAsync(token).ConfigureAwait(false))
                        {
                            var row = new Dictionary<string, object>(properties.Count);
                            for (var i = 0; i < properties.Count; i++)
                            {
                                row[properties[i].Name] = Read(reader.DbDataReader, i, properties[i]);
                            }
                            result.Add(row);
                        }
                    }
                    return result;
                },
                null,
                cancellationToken);
        }

        private IProperty Property(string name)
            => _entity.FindProperty(name) ?? throw new InvalidOperationException($"'{_entity.DisplayName()}.{name}' is not mapped.");

        private static object Read(DbDataReader reader, int ordinal, IProperty property)
        {
            if (reader.IsDBNull(ordinal))
            {
                return null;
            }

            var converter = property.GetTypeMapping().Converter;
            var value = ReadAs(reader, ordinal, converter?.ProviderClrType ?? property.ClrType);
            return converter is null ? value : converter.ConvertFromProvider(value);
        }

        // Typed reads, as EF Core's own materializer does: SQLite, for example, stores DateTime and Guid as text.
        private static object ReadAs(DbDataReader reader, int ordinal, Type type)
        {
            type = Nullable.GetUnderlyingType(type) ?? type;
            if (type == typeof(string)) return reader.GetFieldValue<string>(ordinal);
            if (type == typeof(int)) return reader.GetFieldValue<int>(ordinal);
            if (type == typeof(long)) return reader.GetFieldValue<long>(ordinal);
            if (type == typeof(DateTime)) return reader.GetFieldValue<DateTime>(ordinal);
            if (type == typeof(DateTimeOffset)) return reader.GetFieldValue<DateTimeOffset>(ordinal);
            if (type == typeof(Guid)) return reader.GetFieldValue<Guid>(ordinal);
            if (type == typeof(byte[])) return reader.GetFieldValue<byte[]>(ordinal);
            return reader.GetValue(ordinal);
        }

        internal static OutboxMessage ToOutboxMessage(Dictionary<string, object> row) => new OutboxMessage
        {
            Id = (int)row[nameof(OutboxMessage.Id)],
            MessageId = (string)row[nameof(OutboxMessage.MessageId)],
            Destination = (string)row[nameof(OutboxMessage.Destination)],
            MessageContext = (string)row[nameof(OutboxMessage.MessageContext)],
            MessageBody = (string)row[nameof(OutboxMessage.MessageBody)],
            MessageContentType = (string)row[nameof(OutboxMessage.MessageContentType)],
            SentToOutboxAtUtc = (DateTime)row[nameof(OutboxMessage.SentToOutboxAtUtc)],
            ProcessedFromOutboxAtUtc = (DateTime?)row[nameof(OutboxMessage.ProcessedFromOutboxAtUtc)],
            BatchId = (Guid)row[nameof(OutboxMessage.BatchId)],
            DispatchAttempts = (int)row[nameof(OutboxMessage.DispatchAttempts)],
            NextAttemptAtUtc = (DateTime?)row[nameof(OutboxMessage.NextAttemptAtUtc)]
        };

        internal static InboxMessage ToInboxMessage(Dictionary<string, object> row) => new InboxMessage
        {
            MessageId = (string)row[nameof(InboxMessage.MessageId)],
            ReceivedByInboxAtUtc = (DateTime?)row[nameof(InboxMessage.ReceivedByInboxAtUtc)]
        };

        /// <summary>The primary key's single property. The Inbox and the Outbox map single-column keys.</summary>
        internal string KeyProperty => _entity.FindPrimaryKey().Properties[0].Name;

        /// <summary>
        /// Creates an entity per row. With tracking, returns the tracked instance for a row's key when there is one, as
        /// a tracking LINQ query does, and otherwise attaches the new instance unchanged.
        /// </summary>
        internal List<TEntity> Materialize<[DynamicallyAccessedMembers(EntityMembers)] TEntity>(List<Dictionary<string, object>> rows, Func<Dictionary<string, object>, TEntity> create, bool track)
            where TEntity : class
        {
            var entities = new List<TEntity>(rows.Count);
            var local = _context.Set<TEntity>().Local;
            foreach (var row in rows)
            {
                var entity = create(row);
                if (track)
                {
                    var tracked = local.FindEntryUntyped(new[] { row[KeyProperty] })?.Entity;
                    if (tracked is null)
                    {
                        _context.Attach(entity);
                    }
                    else
                    {
                        entity = tracked;
                    }
                }
                entities.Add(entity);
            }
            return entities;
        }
    }
}
