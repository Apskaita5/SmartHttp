using System;

namespace A5Soft.SmartHttp.Options
{
    /// <summary>
    /// Configuration options for <see cref="PersistenceManager"/>.
    /// </summary>
    public class PersistenceOptions
    {
        /// <summary>
        /// How frequently the background timer writes the current policy state to
        /// storage. Shorter intervals reduce the window of data loss on a crash at
        /// the cost of more frequent I/O.
        /// <para>
        /// Default: 30 seconds. Recommended range: 10 s – 5 min depending on the
        /// volume of traffic and the importance of preserving short-lived EMA updates.
        /// </para>
        /// </summary>
        public TimeSpan SaveInterval { get; set; } = TimeSpan.FromSeconds(30);

        /// <summary>
        /// Maximum age of persisted state that is considered valid to restore on startup.
        /// State older than this threshold is discarded and the policy begins with an
        /// empty learner and zeroed statistics.
        /// <para>
        /// The motivation is that EMA values learned during a burst of errors yesterday
        /// may produce unnecessarily long delays today if the downstream service has
        /// since recovered. Setting a tighter age limit sacrifices continuity of learned
        /// state in exchange for faster convergence to current traffic patterns.
        /// </para>
        /// Default: 24 hours.
        /// </para>
        /// </summary>
        public TimeSpan MaxStateAge { get; set; } = TimeSpan.FromHours(24);
    }
}