using A5Soft.DAL.Core.DbSchema;
using A5Soft.DAL.Core.MicroOrm.Core;
using A5Soft.Http.Logging.Dal.Maps;
using A5Soft.Http.Logging.Dal.Records;
using FluentAssertions;
using System;
using System.Linq;
using Xunit;

namespace A5Soft.Http.Logging.Dal.Tests
{
    /// <summary>
    /// Guards against the mapping mistakes that fail silently: a record property without a field map,
    /// a field map without a column (or the reverse), a nullable text written as "" and a timestamp
    /// that loses its time.
    /// </summary>
    public sealed class MapTests
    {
        [Fact]
        public void Every_attempt_property_is_mapped()
        {
            var map = new OrmEntityMap<HttpAttemptRecord>(typeof(HttpAttemptRecordMap));

            UnmappedProperties(typeof(HttpAttemptRecord), map.GetFieldsForSelect().Select(f => f.PropName))
                .Should().BeEmpty();
        }

        [Fact]
        public void Every_operation_property_is_mapped()
        {
            var map = new OrmEntityMap<HttpOperationRecord>(typeof(HttpOperationRecordMap));

            UnmappedProperties(typeof(HttpOperationRecord), map.GetFieldsForSelect().Select(f => f.PropName))
                .Should().BeEmpty();
        }

        [Fact]
        public void The_attempt_map_and_the_schema_have_the_same_columns()
        {
            var map = new OrmEntityMap<HttpAttemptRecord>(typeof(HttpAttemptRecordMap));

            map.GetFieldsForInsert().Should().BeEquivalentTo(SchemaColumns(HttpLogSchema.AttemptsTable));
        }

        [Fact]
        public void The_operation_map_and_the_schema_have_the_same_columns()
        {
            var map = new OrmEntityMap<HttpOperationRecord>(typeof(HttpOperationRecordMap));

            map.GetFieldsForInsert().Should().BeEquivalentTo(SchemaColumns(HttpLogSchema.OperationsTable));
        }

        [Fact]
        public void The_schema_is_valid()
        {
            var schema = HttpLogSchema.Create();

            schema.GetDataErrorsString().Should().BeNullOrEmpty();
            schema.AllIndexesUnique().Should().BeTrue();
        }

        [Fact]
        public void Missing_text_is_written_as_null_and_times_keep_their_time()
        {
            var map = new OrmEntityMap<HttpAttemptRecord>(typeof(HttpAttemptRecordMap));
            var started = new DateTime(2026, 12, 14, 17, 45, 12, 345);

            var parameters = map.GetParamsForInsert(new HttpAttemptRecord { StartedUtc = started })
                .ToDictionary(p => p.Name, p => p.Value);

            parameters["details_json"].Should().BeNull();
            parameters["error_type"].Should().BeNull();
            parameters["started_utc"].Should().Be(started);
        }


        /// <summary>
        /// Public settable properties of the record that no field map names (the id is mapped by the
        /// identity map).
        /// </summary>
        private static string[] UnmappedProperties(Type recordType, System.Collections.Generic.IEnumerable<string> mapped)
        {
            var mappedSet = mapped.ToHashSet();
            return recordType.GetProperties()
                .Where(p => p.CanWrite && p.SetMethod.IsPublic && p.Name != "Id" && !mappedSet.Contains(p.Name))
                .Select(p => p.Name)
                .ToArray();
        }

        private static string[] SchemaColumns(string table)
        {
            return HttpLogSchema.Create().Tables.Single(t => t.Name == table).Fields
                .Where(f => !f.Autoincrement)
                .Select(f => f.Name)
                .ToArray();
        }
    }
}
