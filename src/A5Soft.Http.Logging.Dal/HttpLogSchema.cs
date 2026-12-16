using A5Soft.DAL.Core.DbSchema;

namespace A5Soft.Http.Logging.Dal
{
    /// <summary>
    /// The database schema of the log (one database or SQLite file per month): tables http_attempts
    /// and http_operations. Created or brought up to date with ISchemaManager.InitDatabaseAsync when
    /// a month's database is first used.
    /// </summary>
    /// <remarks>
    /// <para>There is deliberately no foreign key between the tables: attempts are written before
    /// their operation. They are joined by operation_id, which is indexed in both.</para>
    /// <para>Text columns that are filtered on have a length (VARCHAR on server engines); free text
    /// is TEXT, the details JSON MEDIUMTEXT (up to 16 MB on MySQL). SQLite stores all of them as TEXT.</para>
    /// </remarks>
    public static class HttpLogSchema
    {
        /// <summary>The name of the attempts table.</summary>
        public const string AttemptsTable = "http_attempts";

        /// <summary>The name of the operations table.</summary>
        public const string OperationsTable = "http_operations";


        /// <summary>
        /// Creates the gauge schema of a month's log database.
        /// </summary>
        public static Schema Create()
        {
            var schema = new Schema { Description = "A5Soft.Http request log" };
            schema.Tables.Add(CreateAttemptsTable());
            schema.Tables.Add(CreateOperationsTable());
            schema.SetSafeIndexNames();
            return schema;
        }

        private static TableSchema CreateAttemptsTable()
        {
            var table = new TableSchema { Name = AttemptsTable, Description = "One request sent or rejected by the throttle" };
            table.Fields.Add(new FieldSchema
            {
                Name = "id", DataType = DbDataType.IntegerBig, NotNull = true, Autoincrement = true,
                IndexType = IndexType.Primary
            });
            table.Fields.Add(new FieldSchema { Name = "operation_id", DataType = DbDataType.Char, Length = 32, NotNull = true, IndexType = IndexType.Simple });
            table.Fields.Add(new FieldSchema { Name = "attempt", DataType = DbDataType.Integer, NotNull = true });
            table.Fields.Add(new FieldSchema { Name = "leg", DataType = DbDataType.VarChar, Length = 10, NotNull = true });
            table.Fields.Add(new FieldSchema { Name = "method", DataType = DbDataType.VarChar, Length = 10, NotNull = true });
            table.Fields.Add(new FieldSchema { Name = "priority", DataType = DbDataType.VarChar, Length = 12, NotNull = true });
            table.Fields.Add(new FieldSchema { Name = "host", DataType = DbDataType.VarChar, Length = 255, NotNull = true, IndexType = IndexType.Simple });
            table.Fields.Add(new FieldSchema { Name = "endpoint", DataType = DbDataType.VarChar, Length = 500, NotNull = true });
            table.Fields.Add(new FieldSchema { Name = "path", DataType = DbDataType.VarChar, Length = 1000, NotNull = true });
            table.Fields.Add(new FieldSchema { Name = "started_utc", DataType = DbDataType.DateTime, NotNull = true, IndexType = IndexType.Simple });
            table.Fields.Add(new FieldSchema { Name = "sent_utc", DataType = DbDataType.DateTime, NotNull = false });
            table.Fields.Add(new FieldSchema { Name = "time_to_headers_ms", DataType = DbDataType.Double, NotNull = false });
            table.Fields.Add(new FieldSchema { Name = "duration_ms", DataType = DbDataType.Double, NotNull = false });
            table.Fields.Add(new FieldSchema { Name = "throttle_key", DataType = DbDataType.VarChar, Length = 800, NotNull = false });
            table.Fields.Add(new FieldSchema { Name = "throttle_rule", DataType = DbDataType.VarChar, Length = 100, NotNull = false });
            table.Fields.Add(new FieldSchema { Name = "throttle_wait_ms", DataType = DbDataType.Double, NotNull = true });
            table.Fields.Add(new FieldSchema { Name = "throttle_in_flight", DataType = DbDataType.Integer, NotNull = false });
            table.Fields.Add(new FieldSchema { Name = "throttle_queue_length", DataType = DbDataType.Integer, NotNull = false });
            table.Fields.Add(new FieldSchema { Name = "throttle_rate", DataType = DbDataType.Double, NotNull = false });
            table.Fields.Add(new FieldSchema { Name = "throttle_paused_until_utc", DataType = DbDataType.DateTime, NotNull = false });
            table.Fields.Add(new FieldSchema { Name = "throttle_reject_reason", DataType = DbDataType.VarChar, Length = 500, NotNull = false });
            table.Fields.Add(new FieldSchema { Name = "throttle_lower_bound_ms", DataType = DbDataType.Double, NotNull = false });
            table.Fields.Add(new FieldSchema { Name = "throttle_expected_ms", DataType = DbDataType.Double, NotNull = false });
            table.Fields.Add(new FieldSchema { Name = "status", DataType = DbDataType.Integer, NotNull = false });
            table.Fields.Add(new FieldSchema { Name = "translated_status", DataType = DbDataType.Integer, NotNull = false });
            table.Fields.Add(new FieldSchema { Name = "http_version", DataType = DbDataType.VarChar, Length = 10, NotNull = false });
            table.Fields.Add(new FieldSchema { Name = "content_type", DataType = DbDataType.VarChar, Length = 255, NotNull = false });
            table.Fields.Add(new FieldSchema { Name = "content_length", DataType = DbDataType.IntegerBig, NotNull = false });
            table.Fields.Add(new FieldSchema { Name = "retry_after_ms", DataType = DbDataType.Double, NotNull = false });
            table.Fields.Add(new FieldSchema { Name = "ratelimit_limit", DataType = DbDataType.IntegerBig, NotNull = false });
            table.Fields.Add(new FieldSchema { Name = "ratelimit_remaining", DataType = DbDataType.IntegerBig, NotNull = false });
            table.Fields.Add(new FieldSchema { Name = "ratelimit_reset_utc", DataType = DbDataType.DateTime, NotNull = false });
            table.Fields.Add(new FieldSchema { Name = "ratelimit_policy", DataType = DbDataType.VarChar, Length = 255, NotNull = false });
            table.Fields.Add(new FieldSchema { Name = "outcome", DataType = DbDataType.VarChar, Length = 16, NotNull = true });
            table.Fields.Add(new FieldSchema { Name = "is_transient", DataType = DbDataType.IntegerTiny, NotNull = true });
            table.Fields.Add(new FieldSchema { Name = "blames_server", DataType = DbDataType.IntegerTiny, NotNull = true });
            table.Fields.Add(new FieldSchema { Name = "error_type", DataType = DbDataType.VarChar, Length = 255, NotNull = false });
            table.Fields.Add(new FieldSchema { Name = "error_detail", DataType = DbDataType.Text, NotNull = false });
            table.Fields.Add(new FieldSchema { Name = "next_delay_ms", DataType = DbDataType.Double, NotNull = false });
            table.Fields.Add(new FieldSchema { Name = "details_json", DataType = DbDataType.TextMedium, NotNull = false });
            return table;
        }

        private static TableSchema CreateOperationsTable()
        {
            var table = new TableSchema { Name = OperationsTable, Description = "One call with all its attempts" };
            table.Fields.Add(new FieldSchema
            {
                Name = "id", DataType = DbDataType.IntegerBig, NotNull = true, Autoincrement = true,
                IndexType = IndexType.Primary
            });
            table.Fields.Add(new FieldSchema { Name = "operation_id", DataType = DbDataType.Char, Length = 32, NotNull = true, IndexType = IndexType.Unique });
            table.Fields.Add(new FieldSchema { Name = "kind", DataType = DbDataType.VarChar, Length = 12, NotNull = true });
            table.Fields.Add(new FieldSchema { Name = "started_utc", DataType = DbDataType.DateTime, NotNull = true, IndexType = IndexType.Simple });
            table.Fields.Add(new FieldSchema { Name = "duration_ms", DataType = DbDataType.Double, NotNull = false });
            table.Fields.Add(new FieldSchema { Name = "succeeded", DataType = DbDataType.IntegerTiny, NotNull = false });
            table.Fields.Add(new FieldSchema { Name = "attempts", DataType = DbDataType.Integer, NotNull = true });
            table.Fields.Add(new FieldSchema { Name = "retry_delay_ms", DataType = DbDataType.Double, NotNull = true });
            table.Fields.Add(new FieldSchema { Name = "throttle_wait_ms", DataType = DbDataType.Double, NotNull = true });
            table.Fields.Add(new FieldSchema { Name = "host", DataType = DbDataType.VarChar, Length = 255, NotNull = true });
            table.Fields.Add(new FieldSchema { Name = "endpoint", DataType = DbDataType.VarChar, Length = 500, NotNull = true });
            table.Fields.Add(new FieldSchema { Name = "final_outcome", DataType = DbDataType.VarChar, Length = 16, NotNull = true });
            table.Fields.Add(new FieldSchema { Name = "final_status", DataType = DbDataType.Integer, NotNull = false });
            return table;
        }
    }
}
