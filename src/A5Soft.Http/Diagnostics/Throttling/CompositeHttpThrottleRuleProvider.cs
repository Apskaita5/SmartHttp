using A5Soft.Http.Diagnostics.Context;
using System.Collections.Generic;
using System.Linq;

namespace A5Soft.Http.Diagnostics.Throttling
{
    /// <summary>
    /// Asks several rule providers in order and uses the first rule found
    /// (e.g. learned rules first, the official ones as a fallback).
    /// </summary>
    public sealed class CompositeHttpThrottleRuleProvider : IHttpThrottleRuleProvider
    {
        private readonly IHttpThrottleRuleProvider[] _providers;


        /// <summary>
        /// Creates a provider that asks the providers specified in order.
        /// </summary>
        /// <param name="providers">the providers (null entries are ignored)</param>
        public CompositeHttpThrottleRuleProvider(params IHttpThrottleRuleProvider[] providers)
        {
            _providers = (providers ?? new IHttpThrottleRuleProvider[0]).Where(p => null != p).ToArray();
        }


        /// <summary>
        /// The providers, in the order they are asked.
        /// </summary>
        public IReadOnlyList<IHttpThrottleRuleProvider> Providers => _providers;


        /// <inheritdoc />
        public HttpThrottleRule GetRule(HttpAttemptContext attempt)
        {
            foreach (var provider in _providers)
            {
                var rule = provider.GetRule(attempt);
                if (null != rule) return rule;
            }

            return null;
        }
    }
}
