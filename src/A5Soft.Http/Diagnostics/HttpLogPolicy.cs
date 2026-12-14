using System;

namespace A5Soft.Http.Diagnostics
{
    /// <summary>
    /// What an <see cref="IHttpLogger"/> wants captured.
    /// </summary>
    public sealed class HttpLogPolicy
    {
        /// <summary>
        /// The default of <see cref="MaxBodyChars"/>.
        /// </summary>
        public const int DefaultMaxBodyChars = 16384;

        private double _successDetailSampleRate;
        private int _maxBodyChars = DefaultMaxBodyChars;


        /// <summary>
        /// The share (0 to 1) of successful requests whose full details (<see cref="HttpAttemptDetails"/>)
        /// are captured; failed requests always get them. Default: 0.
        /// </summary>
        public double SuccessDetailSampleRate
        {
            get => _successDetailSampleRate;
            set => _successDetailSampleRate = double.IsNaN(value) ? 0 : Math.Min(1, Math.Max(0, value));
        }

        /// <summary>
        /// The maximum number of characters of request and response body text captured; longer text is cut
        /// and marked (<see cref="HttpBodyInfo.IsTruncated"/>). Default: 16384.
        /// </summary>
        public int MaxBodyChars
        {
            get => _maxBodyChars;
            set => _maxBodyChars = value < 0 ? 0 : value;
        }
    }
}
