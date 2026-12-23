/*
 * Monolith-DS - This file is licensed under AGPLv3
 * Copyright (c) 2026 Monolith-DS Contributors
 * See AGPLv3.txt for details.
 */

using System.Linq;
using System.Net;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using Content.Shared._LuaM.Captcha;
using Robust.Shared.Configuration;
using Robust.Shared.Network;

namespace Content.Server._LuaM.Captcha;

[CVarDefs]
public sealed class CaptchaCVars
{
    public static readonly CVarDef<bool> Enabled =
        CVarDef.Create("luam.captcha_enabled", true, CVar.SERVERONLY);

    // OBSCUR: usernames (comma-separated) that skip the captcha challenge.
    // Configure per-server (e.g. in server_config.toml); no hardcoded defaults are shipped.
    public static readonly CVarDef<string> BypassNames =
        CVarDef.Create("luam.captcha_bypass_names", "", CVar.SERVERONLY);

    // LuaM: captcha challenge limits (OBSCUR port).
    public static readonly CVarDef<int> MaxPendingPerIp =
        CVarDef.Create("luam.captcha_max_pending_per_ip", 32, CVar.SERVERONLY);

    public static readonly CVarDef<int> MaxPendingGlobal =
        CVarDef.Create("luam.captcha_max_pending_global", 4096, CVar.SERVERONLY);

    // LuaM: login flood protection (OBSCUR port).
    public static readonly CVarDef<bool> RateLimitEnabled =
        CVarDef.Create("luam.login_rate_limit_enabled", true, CVar.SERVERONLY);

    public static readonly CVarDef<int> RateLimitCount =
        CVarDef.Create("luam.login_rate_limit_count", 30, CVar.SERVERONLY);

    public static readonly CVarDef<int> RateLimitWindow =
        CVarDef.Create("luam.login_rate_limit_window", 10, CVar.SERVERONLY);
}

internal sealed class LoginCaptcha
{
    internal sealed class Challenge(long expires)
    {
        public readonly long Expires = expires;
        public int Attempts = 3;
        public int Refreshes = 5;
        public string Token = "";
        public string Answer = "";
        public string Image = "";

        public void Generate()
        {
            Token = Convert.ToHexString(RandomNumberGenerator.GetBytes(8));
            Answer = RandomNumberGenerator.GetInt32(1_000_000).ToString("D6");
            Image = CaptchaImage.Draw(Answer);
        }
    }

    private readonly object _lock = new();
    private readonly Dictionary<(IPAddress Address, string Name), Challenge> _pending = new();
    private readonly Dictionary<IPAddress, int> _counts = new();
    private sealed record Pass(NetUserId Id, LoginType Type, string UserName, long Expires)
    {
        public bool Matches(NetUserData user, LoginType type, long now)
            => now < Expires && Type == type &&
               (type.HasStaticUserId() ? user.UserId == Id : user.UserName == UserName);
    }

    private const long ReconnectMs = 30 * 60 * 1000;
    private readonly Dictionary<(IPAddress Address, string Name), Pass> _passes = new();
    private readonly ConditionalWeakTable<NetUserData, string> _solved = new();
    private readonly Func<long> _clock;

    // LuaM: per-IP sliding window login rate limiter (OBSCUR port).
    private readonly Dictionary<IPAddress, Queue<long>> _rateLimits = new();
    private const int MaxRateLimitEntries = 4096;
    private long _nextRateLimitCleanup;
    private bool _rateLimitEnabled = true;
    private int _rateLimitCount = 30;
    private int _rateLimitWindowMs = 10_000;
    private int _maxPendingPerIp = 32;
    private int _maxPendingGlobal = 4096;

    public LoginCaptcha() : this(() => Environment.TickCount64) { }

    internal LoginCaptcha(Func<long> clock)
    {
        _clock = clock;
    }

    // The channel retains the same NetUserData instance through authentication and session creation.
    // Failed connections leave no strong reference here. Reconnects never refresh the deadline.
    public void Connected(IPAddress address, NetUserData user, LoginType type)
    {
        lock (_lock)
        {
            if (!_solved.TryGetValue(user, out var requestedName))
                return;

            _solved.Remove(user);
            _passes[(address, requestedName)] = new Pass(user.UserId, type, user.UserName, _clock() + ReconnectMs);
        }
    }

    private long _nextCleanup;
    private bool _enabled;
    private readonly HashSet<string> _bypassNames = new(StringComparer.OrdinalIgnoreCase);

    public void SetBypassNames(string? names)
    {
        lock (_lock)
        {
            _bypassNames.Clear();
            if (string.IsNullOrWhiteSpace(names))
                return;

            foreach (var bypassName in names.Split(','))
            {
                var trimmed = bypassName.Trim();
                if (trimmed.Length > 0)
                    _bypassNames.Add(trimmed);
            }
        }
    }

    public void SetEnabled(bool enabled)
    {
        lock (_lock)
        {
            _enabled = enabled;
            _passes.Clear();
            _solved.Clear();
            _pending.Clear();
            _counts.Clear();
        }
    }

    public void SetMaxPendingPerIp(int value) => _maxPendingPerIp = Math.Max(1, value);
    public void SetMaxPendingGlobal(int value) => _maxPendingGlobal = Math.Max(1, value);

    public void SetRateLimitEnabled(bool enabled)
    {
        lock (_lock)
        {
            _rateLimitEnabled = enabled;
            if (!enabled)
                _rateLimits.Clear();
        }
    }

    public void SetRateLimitCount(int value) => _rateLimitCount = Math.Max(1, value);

    public void SetRateLimitWindow(int seconds) => _rateLimitWindowMs = Math.Clamp(seconds, 1, 3600) * 1000;

    private void Remove((IPAddress Address, string Name) key)
    {
        _pending.Remove(key);
        if (--_counts[key.Address] == 0)
            _counts.Remove(key.Address);
    }

    private bool AllowAttempt(IPAddress address, long now)
    {
        if (now >= _nextRateLimitCleanup)
        {
            _nextRateLimitCleanup = now + 1000;
            List<IPAddress>? expired = null;
            foreach (var (addr, times) in _rateLimits)
            {
                while (times.Count > 0 && now - times.Peek() >= _rateLimitWindowMs)
                    times.Dequeue();
                if (times.Count == 0)
                    (expired ??= new()).Add(addr);
            }

            if (expired != null)
            {
                foreach (var addr in expired)
                    _rateLimits.Remove(addr);
            }
        }

        if (!_rateLimits.TryGetValue(address, out var queue))
        {
            if (_rateLimits.Count >= MaxRateLimitEntries)
                return false;

            queue = new Queue<long>();
            _rateLimits[address] = queue;
        }

        while (queue.Count > 0 && now - queue.Peek() >= _rateLimitWindowMs)
            queue.Dequeue();

        if (queue.Count >= _rateLimitCount)
            return false;

        queue.Enqueue(now);
        return true;
    }

    public NetDenyReason? Check(IPAddress address, ref string name, out NetManager.IdentityFilter? verify)
    {
        verify = null;
        var now = _clock();

        // LuaM: rate-limit every login attempt per IP before touching captcha/auth/DB.
        lock (_lock)
        {
            if (_rateLimitEnabled && !AllowAttempt(address, now))
                return new NetDenyReason(Loc.GetString("luam-login-rate-limit"));
        }

        var separator = name.IndexOf(CaptchaProtocol.Separator, StringComparison.Ordinal);
        var response = "";
        if (separator >= 0)
        {
            response = name[(separator + CaptchaProtocol.Separator.Length)..];
            name = name[..separator];
        }

        if (!_enabled)
            return null;

        if (name.Length > 128 || response.Length > 32)
            return new NetDenyReason("Invalid login.");

        // OBSCUR: bypass-listed usernames skip the captcha (e.g. the server owner).
        lock (_lock)
        {
            if (_bypassNames.Contains(name.Trim()))
                return null;
        }

        var requestedName = name;
        lock (_lock)
        {
            if (now >= _nextCleanup)
            {
                _nextCleanup = now + 1000;
                foreach (var expired in _passes.Where(p => p.Value.Expires <= now).Select(p => p.Key).ToArray())
                    _passes.Remove(expired);
                foreach (var old in _pending.Where(p => p.Value.Expires <= now).Select(p => p.Key).ToArray())
                    Remove(old);
            }

            if (response.Length == 0 && _passes.TryGetValue((address, name), out var pass) && pass.Expires > now)
            {
                // The requested name is untrusted until the engine resolves the account.
                verify = (user, type) => pass.Matches(user, type, _clock())
                    ? null
                    : CheckAnswer(address, requestedName, "", _clock());
                return null;
            }
        }

        var denial = CheckAnswer(address, name, response, now);
        if (denial == null)
        {
            verify = (user, _) =>
            {
                lock (_lock)
                {
                    if (_enabled)
                    {
                        _solved.Remove(user);
                        _solved.Add(user, requestedName);
                    }
                }

                return null;
            };
        }

        return denial;
    }

    private NetDenyReason? CheckAnswer(IPAddress address, string name, string response, long now)
    {
        lock (_lock)
        {
            var key = (address, name);
            if (_pending.TryGetValue(key, out var previous) && previous.Expires <= now)
                Remove(key);

            if (!_pending.TryGetValue(key, out var challenge))
            {
                var count = _counts.GetValueOrDefault(address);
                if (count >= _maxPendingPerIp || _pending.Count >= _maxPendingGlobal)
                    return new NetDenyReason(Loc.GetString("luam-captcha-busy"));

                challenge = new Challenge(now + 180_000);
                challenge.Generate();
                _pending.Add(key, challenge);
                _counts[address] = count + 1;
            }
            else if (challenge.Attempts > 0 && response.StartsWith(challenge.Token, StringComparison.Ordinal))
            {
                var code = response[challenge.Token.Length..];
                if (code == challenge.Answer)
                {
                    Remove(key);
                    return null;
                }

                if (code == CaptchaProtocol.Refresh)
                {
                    if (challenge.Refreshes > 0)
                    {
                        challenge.Refreshes--;
                        challenge.Generate();
                    }
                }
                else if (--challenge.Attempts > 0)
                    challenge.Generate();
            }

            if (challenge.Attempts == 0)
                return new NetDenyReason(Loc.GetString("luam-captcha-limit"));

            return new NetDenyReason("CAPTCHA", new()
            {
                ["captcha"] = challenge.Image,
                ["token"] = challenge.Token,
                ["tries"] = challenge.Attempts,
                ["changes"] = challenge.Refreshes,
                ["seconds"] = (int)((challenge.Expires - now + 999) / 1000),
            });
        }
    }

    internal Challenge GetChallenge(IPAddress address, string name)
    {
        lock (_lock)
        {
            return _pending[(address, name)];
        }
    }
}
