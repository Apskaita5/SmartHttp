using System.Collections.Generic;

namespace A5Soft.SmartHttp.DTOs
{
    /// <summary>Snapshot of <see cref="AdaptiveLearner"/> EMA state.</summary>
    public class LearnerSnapshot
    {
        /// <summary>Per-attempt EMA data; key = attempt index (0-based).</summary>
        public Dictionary<int, AttemptData> AttemptData { get; set; } = new Dictionary<int, AttemptData>();
    }
}