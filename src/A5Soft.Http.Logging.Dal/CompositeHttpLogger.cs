using A5Soft.Http.Diagnostics;
using A5Soft.Http.Diagnostics.Context;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace A5Soft.Http.Logging.Dal
{
    /// <summary>
    /// Passes every attempt and operation to several loggers, e.g. the database logger and a metrics
    /// logger. One failing logger doesn't keep the others from logging.
    /// </summary>
    /// <remarks>The policy is the widest of the loggers' policies (the highest sample rate, the
    /// largest body limit), so each logger gets at least what it asked for; a logger that wants less
    /// can ignore the rest (e.g. use the details only of failures).</remarks>
    public sealed class CompositeHttpLogger : IHttpLogger
    {
        private readonly IHttpLogger[] _loggers;


        public CompositeHttpLogger(params IHttpLogger[] loggers)
        {
            _loggers = (loggers ?? Array.Empty<IHttpLogger>()).Where(l => null != l).ToArray();
            if (_loggers.Length < 1) throw new ArgumentException("At least one logger is required.", nameof(loggers));

            var policies = _loggers.Select(l => l.Policy ?? new HttpLogPolicy()).ToList();
            Policy = new HttpLogPolicy
            {
                SuccessDetailSampleRate = policies.Max(p => p.SuccessDetailSampleRate),
                MaxBodyChars = policies.Max(p => p.MaxBodyChars)
            };
        }


        /// <inheritdoc />
        public HttpLogPolicy Policy { get; }

        /// <summary>The loggers, in the order they are called.</summary>
        public IReadOnlyList<IHttpLogger> Loggers => _loggers;


        /// <inheritdoc />
        public void LogAttempt(HttpAttemptContext attempt)
        {
            foreach (var logger in _loggers)
            {
                try
                {
                    logger.LogAttempt(attempt);
                }
                catch (Exception ex)
                {
                    Trace.TraceError($"A5Soft.Http logger {logger.GetType().Name} failed: {ex}");
                }
            }
        }

        /// <inheritdoc />
        public void LogOperation(HttpOperationContext operation)
        {
            foreach (var logger in _loggers)
            {
                try
                {
                    logger.LogOperation(operation);
                }
                catch (Exception ex)
                {
                    Trace.TraceError($"A5Soft.Http logger {logger.GetType().Name} failed: {ex}");
                }
            }
        }
    }
}
