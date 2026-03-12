using System.Collections.Generic;

namespace A5Soft.SmartHttp.DTOs
{
    /// <summary>
    /// Full diagnostic view of the policy returned by
    /// <see cref="AdaptiveRetryPolicy.GetAllDiagnostics"/>.
    /// </summary>
    public class PolicyDiagnostics
    {
        /// <summary>
        /// Per-path diagnostics keyed by <c>scheme://host[:port]/path</c>.
        /// </summary>
        public Dictionary<string, EndpointDiagnostics> Endpoints { get; set; } = new Dictionary<string, EndpointDiagnostics>();

        /// <summary>
        /// Per-host diagnostics keyed by <c>scheme://host[:port]</c>.
        /// </summary>
        public Dictionary<string, HostDiagnostics> Hosts { get; set; } = new Dictionary<string, HostDiagnostics>();
    }
}