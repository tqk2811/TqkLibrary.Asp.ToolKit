using System.Collections.Concurrent;

namespace TqkLibrary.Asp.ToolKit.Auth.Api
{
    /// <summary>
    /// Per-process guard of the sliding-expiry write (singleton): at most one touch per session per hold period, so
    /// parallel requests that all see an old <c>LastAccessAt</c> write once, and a failing store is retried after a short
    /// back-off instead of on every request. Keyed by scheme + session id: sessions of different schemes (tables) never
    /// share a hold.
    /// </summary>
    internal sealed class SessionTouchThrottle
    {
        private static readonly TimeSpan PruneEvery = TimeSpan.FromMinutes(1);

        private readonly ConcurrentDictionary<string, DateTimeOffset> _blockedUntil = new(StringComparer.Ordinal);
        private readonly object _pruneLock = new();
        private DateTimeOffset _lastPrune = DateTimeOffset.MinValue;

        /// <summary>True when the caller may touch <paramref name="sessionId"/> now; blocks it for <paramref name="hold"/>.</summary>
        public bool TryBegin(string authenticationScheme, string sessionId, DateTimeOffset now, TimeSpan hold)
        {
            var key = Key(authenticationScheme, sessionId);
            Prune(now);
            var until = now + hold;
            while (true)
            {
                if (_blockedUntil.TryGetValue(key, out var current))
                {
                    if (current > now)
                        return false;
                    if (_blockedUntil.TryUpdate(key, until, current))
                        return true;
                }
                else if (_blockedUntil.TryAdd(key, until))
                {
                    return true;
                }
            }
        }

        /// <summary>The touch failed: allow the next attempt at <paramref name="retryAt"/>.</summary>
        public void Failed(string authenticationScheme, string sessionId, DateTimeOffset retryAt)
            => _blockedUntil[Key(authenticationScheme, sessionId)] = retryAt;

        private static string Key(string authenticationScheme, string sessionId) => authenticationScheme + "\n" + sessionId;

        /// <summary>Number of tracked sessions; for tests.</summary>
        internal int Count => _blockedUntil.Count;

        private void Prune(DateTimeOffset now)
        {
            lock (_pruneLock)
            {
                if (now - _lastPrune < PruneEvery)
                    return;
                _lastPrune = now;
            }
            foreach (var pair in _blockedUntil)
            {
                if (pair.Value <= now)
                    _blockedUntil.TryRemove(pair); // only the exact value seen: a newer block stays
            }
        }
    }
}
