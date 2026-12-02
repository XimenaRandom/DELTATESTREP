using System.Collections.Concurrent;

namespace DELTAAPI.Security;

/// <summary>
/// Mantiene sesiones activas y revocadas en el despliegue de una sola instancia.
/// La cookie se elimina en el cliente, pero este registro impide reutilizar
/// una cookie capturada después del cierre de sesión.
/// Un despliegue con varias instancias requiere un registro y bloqueos compartidos.
/// </summary>
public sealed class SessionRevocationStore
{
    private readonly ConcurrentDictionary<string, DateTimeOffset> _revoked = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ActiveSession> _active = new(StringComparer.Ordinal);
    private readonly object _sync = new();
    private readonly TimeProvider _clock;
    private readonly SemaphoreSlim[] _accountLocks = Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1, 1)).ToArray();

    public SessionRevocationStore(TimeProvider? clock = null) => _clock = clock ?? TimeProvider.System;

    // Login, profile changes and deletion for the same account must be ordered.
    public async ValueTask<IDisposable> LockAccountAsync(int userId)
    {
        var gate = _accountLocks[(int)((uint)userId % (uint)_accountLocks.Length)];
        await gate.WaitAsync();
        return new Release(gate);
    }

    public void Track(int userId, string? sessionId, DateTimeOffset expiresUtc)
    {
        if (userId <= 0 || string.IsNullOrWhiteSpace(sessionId)) return;
        lock (_sync)
        {
            if (IsRevoked(sessionId) || expiresUtc <= _clock.GetUtcNow()) return;
            if (_active.TryGetValue(sessionId, out var existing) && existing.ExpiresUtc > expiresUtc)
                expiresUtc = existing.ExpiresUtc;
            _active[sessionId] = new(userId, expiresUtc);
        }
    }

    public bool HasActiveSession(int userId)
    {
        lock (_sync)
        {
            var now = _clock.GetUtcNow();
            foreach (var key in _active.Where(s => s.Value.ExpiresUtc <= now).Select(s => s.Key).ToArray())
                _active.Remove(key);
            return _active.Values.Any(s => s.UserId == userId);
        }
    }

    public void RevokeUser(int userId)
    {
        lock (_sync)
        {
            foreach (var key in _active.Where(s => s.Value.UserId == userId).Select(s => s.Key).ToArray())
            {
                _revoked[key] = _clock.GetUtcNow();
                _active.Remove(key);
            }
        }
    }

    public void Revoke(string? sessionId)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
            return;

        lock (_sync)
        {
            _revoked[sessionId.Trim()] = _clock.GetUtcNow();
            _active.Remove(sessionId.Trim());
        }
    }

    public bool IsRevoked(string? sessionId)
    {
        return !string.IsNullOrWhiteSpace(sessionId) && _revoked.ContainsKey(sessionId.Trim());
    }

    /// <summary>
    /// Elimina entradas antiguas para que el diccionario no crezca indefinidamente.
    /// </summary>
    public void RemoveOlderThan(TimeSpan age)
    {
        var limit = _clock.GetUtcNow() - age;
        foreach (var entry in _revoked)
        {
            if (entry.Value < limit)
                _revoked.TryRemove(entry.Key, out _);
        }
        lock (_sync)
        {
            var now = _clock.GetUtcNow();
            foreach (var key in _active.Where(s => s.Value.ExpiresUtc <= now).Select(s => s.Key).ToArray())
                _active.Remove(key);
        }
    }

    private sealed record ActiveSession(int UserId, DateTimeOffset ExpiresUtc);
    private sealed class Release(SemaphoreSlim gate) : IDisposable
    {
        public void Dispose() => gate.Release();
    }
}
