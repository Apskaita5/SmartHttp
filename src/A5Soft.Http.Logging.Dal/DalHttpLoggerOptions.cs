using A5Soft.DAL.Core;
using A5Soft.Http.Diagnostics;
using System;
using System.Collections.Generic;

namespace A5Soft.Http.Logging.Dal
{
    /// <summary>
    /// Settings of a <see cref="DalHttpLogger"/>. Set once, before the logger is created.
    /// </summary>
    public sealed class DalHttpLoggerOptions
    {
        /// <summary>
        /// Creates the agent for a month's log database; gets the first moment of the month (UTC).
        /// Required. For SQLite: a new agent for the month's file, e.g.
        /// <c>month => new SqliteAgent("Journal Mode=Wal;Synchronous=Normal;", DalHttpLoggerOptions.MonthlyFilePath(folder, month), null)</c>;
        /// for a server engine: the same agent for every month (partition the tables by month on the server).
        /// The logger disposes the agents it no longer needs.
        /// </summary>
        public Func<DateTime, ISqlAgent> AgentFactory { get; set; }

        /// <summary>
        /// What to capture (passed to the library as <see cref="IHttpLogger.Policy"/>):
        /// by default full details for every failure and 2 % of successes.
        /// </summary>
        public HttpLogPolicy Policy { get; set; } = new HttpLogPolicy { SuccessDetailSampleRate = 0.02 };

        /// <summary>The most entries written in one transaction (default 200).</summary>
        public int BatchSize { get; set; } = 200;

        /// <summary>How long entries may wait before they are written (default 1 s).</summary>
        public TimeSpan FlushInterval { get; set; } = TimeSpan.FromSeconds(1);

        /// <summary>
        /// The most entries waiting to be written (default 20 000); more are dropped (and counted in
        /// <see cref="DalHttpLogger.Dropped"/>) rather than slowing requests down.
        /// </summary>
        public int QueueCapacity { get; set; } = 20_000;

        /// <summary>How many times a failed batch is retried before it is dropped (default 3).</summary>
        public int WriteRetries { get; set; } = 3;

        /// <summary>The wait between the retries of a failed batch (default 1 s).</summary>
        public TimeSpan WriteRetryDelay { get; set; } = TimeSpan.FromSeconds(1);

        /// <summary>How long <see cref="DalHttpLogger.Dispose"/> waits for the queue to be written (default 5 s).</summary>
        public TimeSpan ShutdownTimeout { get; set; } = TimeSpan.FromSeconds(5);

        /// <summary>The most characters of an exception's text kept in the details (default 2 000).</summary>
        public int MaxExceptionChars { get; set; } = 2000;

        /// <summary>Headers whose values are replaced with *** (case insensitive).</summary>
        public ISet<string> RedactedHeaders { get; set; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Authorization", "Proxy-Authorization", "Cookie", "Set-Cookie", "X-Api-Key"
        };

        /// <summary>Query string parameters whose values are replaced with *** (case insensitive).</summary>
        public ISet<string> RedactedQueryParameters { get; set; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "token", "access_token", "api_key", "apikey", "key", "password", "secret"
        };

        /// <summary>Form fields (url encoded or multipart) whose values are replaced with *** (case insensitive).</summary>
        public ISet<string> RedactedFormFields { get; set; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "password", "pass", "pwd", "secret", "token"
        };

        /// <summary>Whether cookie values are replaced with *** (names are kept). Default: true.</summary>
        public bool RedactCookieValues { get; set; } = true;


        /// <summary>
        /// The conventional file path of a month's SQLite log: {folder}/http-yyyy-MM.db.
        /// </summary>
        public static string MonthlyFilePath(string folder, DateTime month)
        {
            if (string.IsNullOrWhiteSpace(folder)) throw new ArgumentNullException(nameof(folder));
            return System.IO.Path.Combine(folder, $"http-{month:yyyy-MM}.db");
        }

        internal void Validate()
        {
            if (null == AgentFactory) throw new ArgumentException($"{nameof(AgentFactory)} is required.");
            if (BatchSize < 1) throw new ArgumentException($"{nameof(BatchSize)} must be positive.");
            if (QueueCapacity < 1) throw new ArgumentException($"{nameof(QueueCapacity)} must be positive.");
            if (FlushInterval <= TimeSpan.Zero) throw new ArgumentException($"{nameof(FlushInterval)} must be positive.");
            if (WriteRetries < 0) throw new ArgumentException($"{nameof(WriteRetries)} cannot be negative.");
        }
    }
}
