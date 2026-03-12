namespace A5Soft.SmartHttp
{
    /// <summary>Possible states of a <see cref="CircuitBreaker"/>.</summary>
    public enum CircuitBreakerStateEnum
    {
        /// <summary>Normal operation; all requests pass through.</summary>
        Closed,
        /// <summary>Circuit tripped; requests are rejected immediately.</summary>
        Open,
        /// <summary>One probe request allowed; success closes, failure re-opens.</summary>
        HalfOpen
    }
}
