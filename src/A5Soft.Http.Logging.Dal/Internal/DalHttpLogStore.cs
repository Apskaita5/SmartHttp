using A5Soft.DAL.Core;
using A5Soft.Http.Logging.Dal.Maps;
using A5Soft.Http.Logging.Dal.Records;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace A5Soft.Http.Logging.Dal.Internal
{
    /// <summary>
    /// Writes log records through A5Soft.DAL: one agent (database or SQLite file) per month,
    /// created by the configured factory and initialized with <see cref="HttpLogSchema"/> on first use.
    /// </summary>
    /// <remarks>
    /// <para>Only the two newest months are kept open (an operation that started on the last day of
    /// a month may still be logged after midnight); older agents are disposed. The SQLite agent opens
    /// a connection per transaction, so a closed month's file is not held and can be deleted.</para>
    /// <para>Used from the logger's background task only, so it needs no locking.</para>
    /// </remarks>
    internal sealed class DalHttpLogStore : IHttpLogStore
    {
        private const int OpenMonths = 2;

        /// <summary>
        /// Every map, passed to every month's ORM service before its first use: the ORM caches
        /// entity maps (and INSERT statements) per entity type for the whole process.
        /// </summary>
        private static readonly Dictionary<Type, Type> Maps = new Dictionary<Type, Type>
        {
            [typeof(HttpAttemptRecord)] = typeof(HttpAttemptRecordMap),
            [typeof(HttpOperationRecord)] = typeof(HttpOperationRecordMap)
        };

        private readonly Func<DateTime, ISqlAgent> _agentFactory;
        private readonly Dictionary<DateTime, MonthStore> _months = new Dictionary<DateTime, MonthStore>();


        public DalHttpLogStore(Func<DateTime, ISqlAgent> agentFactory)
        {
            _agentFactory = agentFactory ?? throw new ArgumentNullException(nameof(agentFactory));
        }


        public async Task WriteAsync(DateTime month, IReadOnlyList<HttpAttemptRecord> attempts,
            IReadOnlyList<HttpOperationRecord> operations)
        {
            var store = await GetMonthAsync(month).ConfigureAwait(false);

            await store.Agent.ExecuteInTransactionAsync(async () =>
            {
                // the entity type is always named explicitly: the ORM maps are declared for it
                foreach (var attempt in attempts)
                    await store.Orm.ExecuteInsertAsync<HttpAttemptRecord>(attempt).ConfigureAwait(false);
                foreach (var operation in operations)
                    await store.Orm.ExecuteInsertAsync<HttpOperationRecord>(operation).ConfigureAwait(false);
            }).ConfigureAwait(false);
        }

        public void Reset(DateTime month)
        {
            if (_months.TryGetValue(month, out var store))
            {
                _months.Remove(month);
                Release(store.Agent);
            }
        }

        public void Dispose()
        {
            var agents = _months.Values.Select(m => m.Agent).Distinct().ToList();
            _months.Clear();
            foreach (var agent in agents) agent.Dispose();
        }


        private async Task<MonthStore> GetMonthAsync(DateTime month)
        {
            if (_months.TryGetValue(month, out var existing)) return existing;

            var agent = _agentFactory(month)
                ?? throw new InvalidOperationException("The agent factory returned null.");
            try
            {
                // never per instance: transaction state must flow with the async context
                agent.UseTransactionPerInstance = false;

                // creates the database (SQLite: the file) and tables, or adds what an older version lacks
                await agent.GetDefaultSchemaManager().InitDatabaseAsync(HttpLogSchema.Create()).ConfigureAwait(false);

                var store = new MonthStore(agent, agent.GetDefaultOrmService(Maps, null));
                _months[month] = store;
                CloseOldMonths();
                return store;
            }
            catch (Exception)
            {
                Release(agent);
                throw;
            }
        }

        private void CloseOldMonths()
        {
            foreach (var month in _months.Keys.OrderByDescending(m => m).Skip(OpenMonths).ToList())
            {
                var agent = _months[month].Agent;
                _months.Remove(month);
                Release(agent);
            }
        }

        /// <summary>
        /// Disposes an agent unless an open month still uses it (a server engine's factory
        /// returns the same agent for every month).
        /// </summary>
        private void Release(ISqlAgent agent)
        {
            if (!_months.Values.Any(m => ReferenceEquals(m.Agent, agent))) agent.Dispose();
        }


        private sealed class MonthStore
        {
            public MonthStore(ISqlAgent agent, IOrmService orm)
            {
                Agent = agent;
                Orm = orm;
            }

            public ISqlAgent Agent { get; }

            public IOrmService Orm { get; }
        }
    }
}
