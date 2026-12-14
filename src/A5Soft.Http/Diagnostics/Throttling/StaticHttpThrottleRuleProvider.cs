using A5Soft.Http.Diagnostics.Context;
using System;
using System.Collections.Generic;
using System.Linq;

namespace A5Soft.Http.Diagnostics.Throttling
{
    /// <summary>
    /// Throttle rules fixed in code or configuration; the most specific matching rule wins
    /// (the first one of equal specificity).
    /// </summary>
    public sealed class StaticHttpThrottleRuleProvider : IHttpThrottleRuleProvider
    {
        private readonly HttpThrottleRule[] _rules;


        /// <summary>
        /// Creates a provider for the rules specified.
        /// </summary>
        /// <param name="rules">the rules (null entries are ignored)</param>
        public StaticHttpThrottleRuleProvider(params HttpThrottleRule[] rules)
            : this((IEnumerable<HttpThrottleRule>)rules) { }

        /// <summary>
        /// Creates a provider for the rules specified.
        /// </summary>
        /// <param name="rules">the rules (null entries are ignored)</param>
        public StaticHttpThrottleRuleProvider(IEnumerable<HttpThrottleRule> rules)
        {
            _rules = (rules ?? Enumerable.Empty<HttpThrottleRule>()).Where(r => null != r).ToArray();

            var duplicate = _rules.GroupBy(r => r.Id, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
            if (null != duplicate) throw new ArgumentException($"Duplicate throttle rule id '{duplicate.Key}'.",
                nameof(rules));
        }


        /// <summary>
        /// The rules of the provider.
        /// </summary>
        public IReadOnlyList<HttpThrottleRule> Rules => _rules;


        /// <inheritdoc />
        public HttpThrottleRule GetRule(HttpAttemptContext attempt)
        {
            if (null == attempt) return null;

            HttpThrottleRule result = null;
            foreach (var rule in _rules)
            {
                if (!rule.Matches(attempt.Url)) continue;
                if (null == result || rule.Specificity > result.Specificity) result = rule;
            }

            return result;
        }
    }
}
