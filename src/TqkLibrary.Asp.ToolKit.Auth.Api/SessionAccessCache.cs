using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using System.Collections.Concurrent;
using TqkLibrary.Asp.ToolKit.Auth.Api.Models;

namespace TqkLibrary.Asp.ToolKit.Auth.Api
{
    /// <summary>
    /// Short cache (singleton) of the per-request session lookup, keyed by authentication scheme + session id, so the API does not query the
    /// session, roles and permissions on EVERY authenticated request. Only a FOUND record is cached; "no such session"
    /// (null) is never cached, so a session created a moment ago is visible on the next request on every instance and
    /// random-id floods cannot grow the cache. Name, email, role
    /// and permission changes therefore apply after at most <see cref="ApiAuthOptions.SessionAccessCacheLifetime"/>
    /// unless the app invalidates.
    /// <para>
    /// Invalidate right after the write succeeds instead of waiting for
    /// <see cref="ApiAuthOptions.SessionAccessCacheLifetime"/>:
    /// <list type="bullet">
    ///   <item><see cref="InvalidateSession(string, string)"/>: one session revoked (sign-out); other sessions stay cached.</item>
    ///   <item><see cref="InvalidateUser(string, string)"/>: every session of a user (password change, account deleted/locked, role or
    ///   name/email change); other users stay cached.</item>
    ///   <item><see cref="InvalidateAll()"/>: permissions of a role changed, role renamed/deleted.</item>
    /// </list>
    /// A monotonic sequence number (a field, never evicted) is read before every load and stored in the entry; each
    /// invalidation stamps its target (session id, user id, or everything) with a NEW sequence number. An entry is
    /// served only when its load started after every stamp that applies to it, so a load in flight during an
    /// invalidation writes an entry that is already stale.
    /// </para>
    /// <para>
    /// Stamps older than the cache lifetime are pruned on an invalidation (at most once per lifetime, minimum 1 second); pruning raises a floor sequence first,
    /// so only entries whose load started before the pruned stamps (already expired, or loads hanging longer than the
    /// lifetime) are dropped: an old stamp can never stop applying.
    /// </para>
    /// <para>
    /// Uses its OWN <see cref="MemoryCache"/>, not the app's shared <see cref="IMemoryCache"/>: if the shared cache had a
    /// <c>SizeLimit</c>, a <c>Set</c> without <c>Size</c> would throw and break authentication of every request.
    /// </para>
    /// <para>
    /// Multiple schemes (each with its own session table): entries, session stamps and user stamps are partitioned by
    /// scheme name, so the same session id or user id in two tables never shares a cache entry or an invalidation. The
    /// overloads WITHOUT a scheme invalidate the id in EVERY scheme (a single-scheme app with a custom scheme name keeps
    /// working unchanged); <see cref="GetAsync(string, Func{CancellationToken, Task{SessionAccessRecord}}, CancellationToken)"/>
    /// without a scheme uses <see cref="SessionTokenDefaults.AuthenticationScheme"/>.
    /// </para>
    /// <para>
    /// Per process: with several API instances an invalidation only reaches the instance that handled the write;
    /// others lag up to the lifetime (or add a shared channel such as Redis pub/sub).
    /// </para>
    /// </summary>
    public sealed class SessionAccessCache : IDisposable
    {
        private sealed record Entry(SessionAccessRecord? Access, DateTimeOffset ExpiresAt, long Sequence);

        private readonly record struct Stamp(long Sequence, DateTimeOffset At);

        private readonly MemoryCache _cache = new(new MemoryCacheOptions());
        private readonly ConcurrentDictionary<string, Stamp> _sessionStamps = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, Stamp> _userStamps = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, Stamp> _anySchemeSessionStamps = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, Stamp> _anySchemeUserStamps = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, Stamp> _schemeStamps = new(StringComparer.Ordinal);
        private readonly object _pruneLock = new();
        private readonly TimeProvider _clock;
        private readonly IOptions<ApiAuthOptions> _options;
        private long _sequence;
        private long _allStamp;
        private long _floor;
        private DateTimeOffset _lastPrune = DateTimeOffset.MinValue;

        public SessionAccessCache(TimeProvider clock, IOptions<ApiAuthOptions> options)
        {
            ArgumentNullException.ThrowIfNull(clock);
            ArgumentNullException.ThrowIfNull(options);
            _clock = clock;
            _options = options;
        }

        /// <summary>
        /// <see cref="GetAsync(string, string, Func{CancellationToken, Task{SessionAccessRecord}}, CancellationToken)"/> of
        /// the default scheme (<see cref="SessionTokenDefaults.AuthenticationScheme"/>) ONLY. An app that registered its
        /// scheme under a custom name must call the scheme overload with that name: entries stored by this overload are
        /// NOT the entries the handler of the custom scheme reads, so they never share cache entries or invalidations by scheme.
        /// </summary>
        public Task<SessionAccessRecord?> GetAsync(string sessionId,
            Func<CancellationToken, Task<SessionAccessRecord?>> load, CancellationToken cancellationToken = default)
            => GetAsync(SessionTokenDefaults.AuthenticationScheme, sessionId, load, cancellationToken);

        /// <summary>
        /// The cached record of <paramref name="sessionId"/> of scheme <paramref name="authenticationScheme"/> when still
        /// valid, otherwise the result of <paramref name="load"/> (cached for the cache lifetime; a null "no such session"
        /// is NOT cached). The caller still checks the secret, user, revocation and expiry of the record on every request.
        /// </summary>
        public async Task<SessionAccessRecord?> GetAsync(string authenticationScheme, string sessionId,
            Func<CancellationToken, Task<SessionAccessRecord?>> load, CancellationToken cancellationToken = default)
        {
            ArgumentException.ThrowIfNullOrEmpty(authenticationScheme);
            ArgumentException.ThrowIfNullOrEmpty(sessionId);
            ArgumentNullException.ThrowIfNull(load);
            var key = Key(authenticationScheme, sessionId);

            // Read the sequence BEFORE loading: an invalidation during the load stamps a higher number.
            var sequence = Interlocked.Read(ref _sequence);

            if (_cache.TryGetValue(key, out Entry? hit) && hit is not null
                && hit.ExpiresAt > _clock.GetUtcNow()
                && IsCurrent(hit, authenticationScheme, sessionId))
            {
                return hit.Access;
            }

            var access = await load(cancellationToken).ConfigureAwait(false);
            var lifetime = _options.Value.SessionAccessCacheLifetime;
            if (access is not null && lifetime > TimeSpan.Zero)
                _cache.Set(key, new Entry(access, _clock.GetUtcNow().Add(lifetime), sequence), lifetime);
            else
                _cache.Remove(key);
            return access;
        }

        /// <summary>
        /// Replaces the cached record of <paramref name="sessionId"/> with <paramref name="access"/> (same user) after
        /// the app persisted it (sliding expiry touched), keeping the entry's expiry and load sequence: an entry that is
        /// missing, expired or invalidated is not recreated, and an invalidation racing with this call still wins.
        /// </summary>
        internal void TryUpdate(string sessionId, SessionAccessRecord access)
            => TryUpdate(SessionTokenDefaults.AuthenticationScheme, sessionId, access);

        /// <inheritdoc cref="TryUpdate(string, SessionAccessRecord)"/>
        internal void TryUpdate(string authenticationScheme, string sessionId, SessionAccessRecord access)
        {
            ArgumentException.ThrowIfNullOrEmpty(authenticationScheme);
            ArgumentException.ThrowIfNullOrEmpty(sessionId);
            ArgumentNullException.ThrowIfNull(access);
            var key = Key(authenticationScheme, sessionId);
            if (!_cache.TryGetValue(key, out Entry? hit) || hit?.Access is null
                || !string.Equals(hit.Access.UserId, access.UserId, StringComparison.Ordinal)
                || !IsCurrent(hit, authenticationScheme, sessionId))
                return;
            var remaining = hit.ExpiresAt - _clock.GetUtcNow();
            if (remaining <= TimeSpan.Zero)
                return;
            _cache.Set(key, hit with { Access = access }, remaining);
        }

        /// <summary>
        /// Drops the cached result of one session (session just revoked) in EVERY scheme; other sessions stay cached.
        /// With several schemes prefer <see cref="InvalidateSession(string, string)"/>.
        /// </summary>
        public void InvalidateSession(string sessionId)
        {
            ArgumentException.ThrowIfNullOrEmpty(sessionId);
            AddStamp(_anySchemeSessionStamps, sessionId);
        }

        /// <summary>Drops the cached result of one session of scheme <paramref name="authenticationScheme"/>.</summary>
        public void InvalidateSession(string authenticationScheme, string sessionId)
        {
            ArgumentException.ThrowIfNullOrEmpty(authenticationScheme);
            ArgumentException.ThrowIfNullOrEmpty(sessionId);
            var key = Key(authenticationScheme, sessionId);
            AddStamp(_sessionStamps, key);
            _cache.Remove(key);
        }

        /// <summary>
        /// Drops the cached results of every session of a user; other users stay cached. Call it after any change of the
        /// user that the handler reads from the cache: password change, role/name/email change, and also after
        /// UNLOCKING or enabling a user (the locked state is cached too, so the user stays locked out until the lifetime ends).
        /// </summary>
        /// <remarks>Applies to the user id in EVERY scheme; with several schemes prefer <see cref="InvalidateUser(string, string)"/>.</remarks>
        public void InvalidateUser(string userId)
        {
            ArgumentException.ThrowIfNullOrEmpty(userId);
            AddStamp(_anySchemeUserStamps, userId);
        }

        /// <summary>Drops the cached results of every session of a user of scheme <paramref name="authenticationScheme"/>.</summary>
        public void InvalidateUser(string authenticationScheme, string userId)
        {
            ArgumentException.ThrowIfNullOrEmpty(authenticationScheme);
            ArgumentException.ThrowIfNullOrEmpty(userId);
            AddStamp(_userStamps, Key(authenticationScheme, userId));
        }

        /// <summary>Drops every result of every scheme.</summary>
        public void InvalidateAll()
        {
            var sequence = Interlocked.Increment(ref _sequence);
            InterlockedMax(ref _allStamp, sequence);
        }

        /// <summary>Drops every result of scheme <paramref name="authenticationScheme"/>; other schemes stay cached.</summary>
        public void InvalidateAll(string authenticationScheme)
        {
            ArgumentException.ThrowIfNullOrEmpty(authenticationScheme);
            // Never pruned: one stamp per scheme name.
            var sequence = Interlocked.Increment(ref _sequence);
            _schemeStamps.AddOrUpdate(authenticationScheme, new Stamp(sequence, _clock.GetUtcNow()),
                (_, old) => old.Sequence > sequence ? old : new Stamp(sequence, _clock.GetUtcNow()));
        }

        /// <summary>Number of invalidation stamps currently kept (session + user, any scheme); for tests.</summary>
        internal int StampCount => _sessionStamps.Count + _userStamps.Count + _anySchemeSessionStamps.Count + _anySchemeUserStamps.Count;

        /// <inheritdoc />
        public void Dispose() => _cache.Dispose();

        /// <summary>
        /// True when the entry's load started after every invalidation that applies to it. Stamps are read BEFORE the
        /// floor: pruning raises the floor before removing a stamp, so a stamp removed meanwhile is covered by the floor.
        /// </summary>
        private bool IsCurrent(Entry entry, string authenticationScheme, string sessionId)
        {
            if (IsStale(_sessionStamps, Key(authenticationScheme, sessionId), entry) || IsStale(_anySchemeSessionStamps, sessionId, entry))
                return false;
            if (entry.Access is not null
                && (IsStale(_userStamps, Key(authenticationScheme, entry.Access.UserId), entry) || IsStale(_anySchemeUserStamps, entry.Access.UserId, entry)))
                return false;
            if (IsStale(_schemeStamps, authenticationScheme, entry))
                return false;
            return entry.Sequence >= Interlocked.Read(ref _allStamp) && entry.Sequence >= Interlocked.Read(ref _floor);
        }

        private static bool IsStale(ConcurrentDictionary<string, Stamp> stamps, string key, Entry entry)
            => stamps.TryGetValue(key, out var stamp) && entry.Sequence < stamp.Sequence;

        /// <summary>Scheme names never contain a line feed in practice; the separator keeps (scheme, id) pairs distinct.</summary>
        private static string Key(string authenticationScheme, string id) => authenticationScheme + "\n" + id;

        private void AddStamp(ConcurrentDictionary<string, Stamp> stamps, string key)
        {
            var now = _clock.GetUtcNow();
            var sequence = Interlocked.Increment(ref _sequence);
            stamps.AddOrUpdate(key, new Stamp(sequence, now),
                (_, old) => old.Sequence > sequence ? old : new Stamp(sequence, now));
            Prune(now);
        }

        /// <summary>
        /// Removes stamps older than the cache lifetime (raising the floor first). Runs at most once per
        /// max(lifetime, 1 second) so a burst of invalidations does not scan the stamps every time.
        /// </summary>
        private void Prune(DateTimeOffset now)
        {
            var lifetime = _options.Value.SessionAccessCacheLifetime;
            var interval = lifetime > TimeSpan.FromSeconds(1) ? lifetime : TimeSpan.FromSeconds(1);
            var cutoff = now - (lifetime > TimeSpan.Zero ? lifetime : TimeSpan.Zero) - TimeSpan.FromSeconds(1);
            lock (_pruneLock)
            {
                if (now - _lastPrune < interval)
                    return;
                _lastPrune = now;
                PruneLocked(_sessionStamps, cutoff);
                PruneLocked(_userStamps, cutoff);
                PruneLocked(_anySchemeSessionStamps, cutoff);
                PruneLocked(_anySchemeUserStamps, cutoff);
            }
        }

        private void PruneLocked(ConcurrentDictionary<string, Stamp> stamps, DateTimeOffset cutoff)
        {
            foreach (var pair in stamps)
            {
                if (pair.Value.At >= cutoff)
                    continue;
                InterlockedMax(ref _floor, pair.Value.Sequence);
                // Only removes the exact stamp seen: a newer stamp written meanwhile stays.
                stamps.TryRemove(pair);
            }
        }

        private static void InterlockedMax(ref long target, long value)
        {
            var current = Interlocked.Read(ref target);
            while (value > current)
            {
                var previous = Interlocked.CompareExchange(ref target, value, current);
                if (previous == current)
                    return;
                current = previous;
            }
        }
    }
}
