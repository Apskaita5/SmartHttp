namespace A5Soft.SmartHttp.DTOs
{
    /// <summary>EMA values and derived suggestion for a single attempt position.</summary>
    public class AttemptData
    {
        /// <summary>EMA of delays that preceded a success, in ms. Null if no successes yet.</summary>
        public double? SuccessEmaMs { get; set; }

        /// <summary>EMA of delays that still resulted in failure, in ms. Null if no failures yet.</summary>
        public double? FailureEmaMs { get; set; }

        /// <summary>Current blended suggestion from the learner, in ms.</summary>
        public double? SuggestedDelayMs { get; set; }
    }
}