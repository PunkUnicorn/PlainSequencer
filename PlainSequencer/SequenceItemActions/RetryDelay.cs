using System;

namespace PlainSequencer.SequenceItemActions
{
    /// <summary>
    /// How long a step waits before each retry, from its retry_type
    /// </summary>
    public static class RetryDelay
    {
        private const int MostRetriesForAutoToBeSlow = 5;

        public static bool IsSlow(string retryType, int maxRetries) => retryType?.Trim().ToLowerInvariant() switch
        {
            null or "" or "auto" => maxRetries <= MostRetriesForAutoToBeSlow,
            "slow-backoff" => true,
            "fast-backoff" => false,
            _ => throw new ArgumentException($"Unknown retry_type '{retryType}'. Use slow-backoff, fast-backoff or auto")
        };

        /// <param name="retry">1 for the first retry</param>
        public static TimeSpan Get(bool isSlow, int retry)
        {
            var (first, longest) = isSlow ? (1.0, 30.0) : (0.1, 2.0);
            return TimeSpan.FromSeconds(Math.Min(longest, first * Math.Pow(2, retry - 1)));
        }
    }
}
