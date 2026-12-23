#nullable enable
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.WebSockets;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Threading;
using Content.Client._NF.Voice;
using Content.IntegrationTests.Pair;
using Content.Shared._NF.CCVar;
using Content.Shared._NF.Voice;
using Content.Shared.Input;
using Robust.Client.Input;
using Robust.Server.Player;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Input.Binding;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._NF.Voice;

/// <summary>
/// End-to-end check of the SS14 proximity voice integration against a real voice-proxy:
/// spawns a character on a pooled server+client, then drives the real proxy HTTP API and asserts that
/// session creation, name/position sync, push-to-talk, mode cycling, link delivery and detach cleanup work.
/// Requires a voice-proxy on http://localhost:5213 whose Voice__ApiKey matches the VOICE_API_KEY
/// environment variable (dev-only placeholder default: dev-secret; otherwise the test is skipped).
/// </summary>
[TestFixture]
public sealed class VoiceIntegrationTest
{
    private const string ApiUrl = "http://localhost:5213";

    // Dev-only placeholder for the local test proxy (started with Voice__ApiKey=dev-secret).
    // Override via the VOICE_API_KEY environment variable; never commit a real key here.
    private static readonly string ApiKey = Environment.GetEnvironmentVariable("VOICE_API_KEY") ?? "dev-secret";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(5) };

    private static bool ProxyAvailable()
    {
        try
        {
            using var resp = Http.GetAsync($"{ApiUrl}/healthz").GetAwaiter().GetResult();
            return resp.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    private static async Task<JsonElement?> GetProxySession(string id)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, $"{ApiUrl}/api/v1/voice/sessions/{id}");
        req.Headers.TryAddWithoutValidation("X-Api-Key", ApiKey);
        using var resp = await Http.SendAsync(req);
        if (resp.StatusCode == HttpStatusCode.NotFound)
            return null;
        if (!resp.IsSuccessStatusCode)
        {
            var error = await resp.Content.ReadAsStringAsync();
            throw new InvalidOperationException($"GET session {id} -> HTTP {(int)resp.StatusCode}: {error}");
        }

        var text = await resp.Content.ReadAsStringAsync();
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private static async Task<JsonElement> WaitProxy(TestPair pair, string id, Func<JsonElement, bool> predicate, string what)
    {
        string? last = null;
        for (var i = 0; i < 200; i++)
        {
            await pair.RunTicksSync(2);
            await Task.Delay(25);
            var view = await GetProxySession(id);
            last = view?.GetRawText();
            if (view is { } v && predicate(v))
                return v;
        }

        Assert.Fail($"Timed out waiting for voice proxy state: {what}; last view: {last}");
        throw new InvalidOperationException();
    }

    private static async Task WaitProxyGone(TestPair pair, string id)
    {
        for (var i = 0; i < 200; i++)
        {
            await pair.RunTicksSync(2);
            await Task.Delay(25);
            if (await GetProxySession(id) == null)
                return;
        }

        Assert.Fail($"Voice session {id} was not removed from the proxy");
    }

    private static async Task SetKey(TestPair pair, BoundKeyFunction key, BoundKeyState state)
    {
        var client = pair.Client;
        var entMan = client.ResolveDependency<IEntityManager>();
        var inputManager = client.ResolveDependency<IInputManager>();
        var inputSystem = entMan.System<Robust.Client.GameObjects.InputSystem>();
        var timing = client.ResolveDependency<IGameTiming>();
        var session = client.Session;
        if (session == null)
            return;

        await client.WaitPost(() =>
        {
            var uid = session.AttachedEntity ?? EntityUid.Invalid;
            var coords = uid.Valid ? entMan.GetComponent<TransformComponent>(uid).Coordinates : EntityCoordinates.Invalid;
            var funcId = inputManager.NetworkBindMap.KeyFunctionID(key);
            var message = new ClientFullInputCmdMessage(timing.CurTick, timing.TickFraction, funcId)
            {
                State = state,
                Coordinates = coords,
                ScreenCoordinates = default,
                Uid = uid,
            };
            inputSystem.HandleInputCommand(session, key, message);
        });
    }

    private static async Task WaitClientLink(TestPair pair, Func<string?, bool> predicate, string what)
    {
        for (var i = 0; i < 100; i++)
        {
            await pair.RunTicksSync(2);
            string? link = null;
            await pair.Client.WaitPost(() => link = pair.Client.System<VoiceClientSystem>().LastUrl);
            if (predicate(link))
                return;
        }

        Assert.Fail($"Timed out waiting for the client voice link: {what}");
    }

    private readonly record struct VoiceSnapshot(bool Found, int Mode, int Range, bool Speaking, float VoiceLevel, bool CanSpeak, bool Connected);

    private static async Task<VoiceSnapshot> ReadServerVoiceState(TestPair pair, EntityUid uid)
    {
        VoiceSnapshot snapshot = default;
        await pair.Server.WaitPost(() =>
        {
            var entMan = pair.Server.ResolveDependency<IEntityManager>();
            if (entMan.TryGetComponent<VoiceStateComponent>(uid, out var comp))
                snapshot = new VoiceSnapshot(true, comp.Mode, comp.Range, comp.Speaking, comp.VoiceLevel, comp.CanSpeak, comp.Connected);
        });
        return snapshot;
    }

    private static async Task<VoiceSnapshot> WaitServerVoiceState(TestPair pair, EntityUid uid, Func<VoiceSnapshot, bool> predicate, string what)
    {
        VoiceSnapshot snapshot = default;
        for (var i = 0; i < 100; i++)
        {
            await pair.RunTicksSync(2);
            snapshot = await ReadServerVoiceState(pair, uid);
            if (snapshot.Found && predicate(snapshot))
                return snapshot;
            await Task.Delay(15);
        }

        Assert.Fail($"Timed out waiting for server VoiceStateComponent: {what} (found={snapshot.Found}, mode={snapshot.Mode}, speaking={snapshot.Speaking})");
        return snapshot;
    }

    private static async Task WaitServerNoVoiceState(TestPair pair, EntityUid uid, string what)
    {
        for (var i = 0; i < 100; i++)
        {
            await pair.RunTicksSync(2);
            var snapshot = await ReadServerVoiceState(pair, uid);
            if (!snapshot.Found)
                return;
            await Task.Delay(15);
        }

        Assert.Fail($"VoiceStateComponent is still present on the character: {what}");
    }

    private static async Task<VoiceSnapshot> WaitClientVoiceState(TestPair pair, Func<VoiceSnapshot, bool> predicate, string what)
    {
        var client = pair.Client;
        VoiceSnapshot snapshot = default;
        for (var i = 0; i < 100; i++)
        {
            await pair.RunTicksSync(2);
            snapshot = default;
            await client.WaitPost(() =>
            {
                var entMan = client.ResolveDependency<IEntityManager>();
                var local = client.ResolveDependency<Robust.Client.Player.IPlayerManager>().LocalEntity;
                if (local is { Valid: true } uid && entMan.TryGetComponent<VoiceStateComponent>(uid, out var comp))
                    snapshot = new VoiceSnapshot(true, comp.Mode, comp.Range, comp.Speaking, comp.VoiceLevel, comp.CanSpeak, comp.Connected);
            });
            if (snapshot.Found && predicate(snapshot))
                return snapshot;
            await Task.Delay(15);
        }

        Assert.Fail($"Timed out waiting for client VoiceStateComponent: {what} (found={snapshot.Found}, mode={snapshot.Mode}, speaking={snapshot.Speaking})");
        return snapshot;
    }

    [Test]
    public async Task PlayerVoiceLifecycle()
    {
        if (!ProxyAvailable())
            Assert.Ignore($"voice-proxy is not running at {ApiUrl}; start it with Voice__ApiKey={ApiKey}");

        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var server = pair.Server;
        var client = pair.Client;
        var map = await pair.CreateTestMap();

        var sEntMan = server.ResolveDependency<IEntityManager>();
        var sPlayerMan = server.ResolveDependency<IPlayerManager>();

        var clientSession = client.Session;
        Assert.That(clientSession, Is.Not.Null, "pooled client has no local session");
        var sSession = sPlayerMan.GetSessionById(clientSession!.UserId);
        var id = sSession.UserId.UserId.ToString("N");

        // Never pop a real browser window from the test client.
        await client.WaitPost(() => client.CfgMan.SetCVar(VoiceCVars.AutoOpen, false));

        EntityUid player = default;
        EntityUid second = default;

        try
        {
            await server.WaitPost(() =>
            {
                server.CfgMan.SetCVar(VoiceCVars.ApiUrl, ApiUrl);
                server.CfgMan.SetCVar(VoiceCVars.ApiKey, ApiKey);
                server.CfgMan.SetCVar(VoiceCVars.SyncInterval, 0.05f);
                server.CfgMan.SetCVar(VoiceCVars.Enabled, true);
            });

            // Connected client without a character is in the lobby: the voice session and link are
            // issued right away, in a private lobby zone with no speaking permission.
            var lobbyView = await WaitProxy(pair, id, v =>
                (v.GetProperty("zone").GetString() ?? string.Empty).StartsWith("lobby:")
                && !v.GetProperty("canSpeak").GetBoolean()
                && !v.GetProperty("transmitting").GetBoolean(), "lobby voice session");
            Assert.That(lobbyView.GetProperty("name").GetString(), Is.Not.Empty);
            await WaitClientLink(pair, link => link != null && link.Contains("?token=", StringComparison.Ordinal), "link in lobby");
            string? lobbyLink = null;
            await client.WaitPost(() => lobbyLink = client.System<VoiceClientSystem>().LastUrl);
            Assert.That(lobbyLink, Is.Not.Null, "client did not receive the voice link in the lobby");

            // Spawn and attach a character: the same voice session moves to the character's map/position.
            await server.WaitPost(() =>
            {
                player = sEntMan.SpawnEntity("MobHuman", map.GridCoords);
                sEntMan.System<MetaDataSystem>().SetEntityName(player, "Voice Test Crew");
                sPlayerMan.SetAttachedEntity(sSession, player);
            });
            await pair.RunTicksSync(5);

            var view = await WaitProxy(pair, id, v => v.GetProperty("name").GetString() == "Voice Test Crew", "session updated on attach");
            await client.WaitPost(() => lobbyLink = client.System<VoiceClientSystem>().LastUrl);
            Assert.That(lobbyLink, Is.Not.Null, "voice link must stay the same after attach");
            Assert.Multiple(() =>
            {
                Assert.That(view.GetProperty("zone").GetString(), Is.EqualTo($"map:{map.MapUid.Id}"));
                Assert.That(view.GetProperty("mode").GetInt32(), Is.EqualTo(1));
                Assert.That(view.GetProperty("transmitting").GetBoolean(), Is.False);
                Assert.That(view.GetProperty("canSpeak").GetBoolean(), Is.True);
            });

            await WaitClientLink(pair, link => link != null && link.Contains("?token=", StringComparison.Ordinal), "link with token");

            // Connect a fake voice page to the proxy so the test can report microphone loudness
            // (the page does this in the browser while PTT is held).
            string? linkUrl = null;
            await client.WaitPost(() => linkUrl = client.System<VoiceClientSystem>().LastUrl);
            Assert.That(linkUrl, Is.Not.Null, "client did not receive the voice link");
            var token = Uri.UnescapeDataString(linkUrl!.Split("token=", 2)[1]);
            using var pageSocket = new ClientWebSocket();
            await pageSocket.ConnectAsync(new Uri($"{ApiUrl.Replace("http://", "ws://")}/ws?token={Uri.EscapeDataString(token)}"), CancellationToken.None);

            // The networked voice state is created on the character and replicated to the client
            // (the client draws the speaking icon and HUD from it).
            await WaitServerVoiceState(pair, player, s => s.Mode == 1 && s.Range == 10 && !s.Speaking && s.CanSpeak, "initial state on the character");
            await WaitClientVoiceState(pair, s => s.Mode == 1 && s.Range == 10 && !s.Speaking && s.CanSpeak, "initial state on the client");

            // Default settings from Options → Voice are pushed to the proxy on session creation.
            Assert.Multiple(() =>
            {
                Assert.That(view.GetProperty("ranges").EnumerateArray().Select(x => x.GetInt32()).ToArray(), Is.EqualTo(new[] { 3, 10, 16 }));
                Assert.That(view.GetProperty("volume").GetDouble(), Is.EqualTo(1d).Within(0.001));
            });

            // Changing the client CVars (what the Options → Voice tab does) must reach the proxy.
            await client.WaitPost(() =>
            {
                client.CfgMan.SetCVar(VoiceCVars.Volume, 0.4f);
                client.CfgMan.SetCVar(VoiceCVars.RangeQuiet, 2);
                client.CfgMan.SetCVar(VoiceCVars.RangeNormal, 7);
                client.CfgMan.SetCVar(VoiceCVars.RangeLoud, 14);
            });
            await WaitProxy(pair, id, v =>
                v.GetProperty("ranges").EnumerateArray().Select(x => x.GetInt32()).SequenceEqual(new[] { 2, 7, 14 })
                && Math.Abs(v.GetProperty("volume").GetDouble() - 0.4) < 0.001, "voice settings (ranges + volume) reached the proxy");
            // The character state (HUD) reflects the active range of the current mode (normal -> 7 tiles).
            await WaitServerVoiceState(pair, player, s => s.Mode == 1 && s.Range == 7, "HUD state shows the configured normal range");
            await WaitClientVoiceState(pair, s => s.Range == 7, "configured normal range replicated to the client");

            // Out-of-bounds values are clamped on the client and again on the server before reaching the proxy.
            await client.WaitPost(() => client.CfgMan.SetCVar(VoiceCVars.RangeQuiet, 99));
            await WaitProxy(pair, id, v => v.GetProperty("ranges").EnumerateArray().Select(x => x.GetInt32()).SequenceEqual(new[] { 3, 7, 14 }), "out-of-range voice setting clamped");
            await client.WaitPost(() => client.CfgMan.SetCVar(VoiceCVars.RangeQuiet, 2));
            await WaitProxy(pair, id, v => v.GetProperty("ranges").EnumerateArray().Select(x => x.GetInt32()).SequenceEqual(new[] { 2, 7, 14 }), "quiet range restored to 2");

            // Movement and rename are pushed to the proxy.
            await server.WaitPost(() =>
            {
                sEntMan.System<SharedTransformSystem>().SetWorldPosition(player, new Vector2(7.25f, 3.5f));
                sEntMan.System<MetaDataSystem>().SetEntityName(player, "Voice Test Renamed");
            });
            await WaitProxy(pair, id, v =>
                v.GetProperty("name").GetString() == "Voice Test Renamed"
                && Math.Abs(v.GetProperty("x").GetDouble() - 7.25) < 0.001
                && Math.Abs(v.GetProperty("y").GetDouble() - 3.5) < 0.001, "position and name update");

            // Push-to-talk key: hold and release. The proxy state and the character's Speaking flag
            // (speaking icon / HUD) must follow, on the server and on the client.
            await SetKey(pair, ContentKeyFunctions.VoicePushToTalk, BoundKeyState.Down);
            await WaitProxy(pair, id, v => v.GetProperty("transmitting").GetBoolean(), "PTT pressed");
            await WaitServerVoiceState(pair, player, s => s.Speaking, "Speaking=true on the character while PTT is held");
            await WaitClientVoiceState(pair, s => s.Speaking, "Speaking=true replicated to the client");

            // PTT held but silent: VoiceLevel stays at 0 so the indicator does not pulse.
            var silent = await ReadServerVoiceState(pair, player);
            Assert.That(silent.VoiceLevel, Is.EqualTo(0f).Within(0.001f), "VoiceLevel must stay 0 while the microphone is silent");

            // The page reports microphone loudness; the server polls the proxy (~10 Hz) and
            // replicates the level to clients for the pulsing speaking indicator.
            var voiceJson = Encoding.UTF8.GetBytes("{\"type\":\"voice\",\"level\":0.8}");
            await pageSocket.SendAsync(voiceJson, WebSocketMessageType.Text, true, CancellationToken.None);
            await WaitServerVoiceState(pair, player, s => s.Speaking && s.VoiceLevel > 0.5f, "VoiceLevel from the page replicated to the server");
            await WaitClientVoiceState(pair, s => s.Speaking && s.VoiceLevel > 0.5f, "VoiceLevel replicated to the client");

            await SetKey(pair, ContentKeyFunctions.VoicePushToTalk, BoundKeyState.Up);
            await WaitProxy(pair, id, v => !v.GetProperty("transmitting").GetBoolean(), "PTT released");
            await WaitServerVoiceState(pair, player, s => !s.Speaking && s.VoiceLevel <= 0.001f, "Speaking=false and VoiceLevel=0 on the character after PTT release");
            await WaitClientVoiceState(pair, s => !s.Speaking && s.VoiceLevel <= 0.001f, "Speaking=false and VoiceLevel=0 replicated to the client");

            // Mode cycle key: normal (1) -> loud (2) -> quiet (0).
            await SetKey(pair, ContentKeyFunctions.VoiceCycleMode, BoundKeyState.Down);
            await SetKey(pair, ContentKeyFunctions.VoiceCycleMode, BoundKeyState.Up);
            await WaitProxy(pair, id, v => v.GetProperty("mode").GetInt32() == 2, "mode switched to loud");
            await WaitServerVoiceState(pair, player, s => s.Mode == 2 && s.Range == 14, "mode 2 on the character with loud range 14");
            await WaitClientVoiceState(pair, s => s.Mode == 2 && s.Range == 14, "loud range replicated to the client");
            await SetKey(pair, ContentKeyFunctions.VoiceCycleMode, BoundKeyState.Down);
            await SetKey(pair, ContentKeyFunctions.VoiceCycleMode, BoundKeyState.Up);
            await WaitProxy(pair, id, v => v.GetProperty("mode").GetInt32() == 0, "mode switched to quiet");
            await WaitServerVoiceState(pair, player, s => s.Mode == 0 && s.Range == 2, "mode 0 on the character with quiet range 2");
            await WaitClientVoiceState(pair, s => s.Mode == 0 && s.Range == 2, "quiet range replicated to the client");

            // Detach (death/ghost): the session and browser page stay; the player is moved to a private
            // lobby zone with canSpeak=false and the voice state is removed from the old character.
            await server.WaitPost(() => sPlayerMan.SetAttachedEntity(sSession, null));
            await WaitProxy(pair, id, v =>
                (v.GetProperty("zone").GetString() ?? string.Empty).StartsWith("lobby:")
                && !v.GetProperty("canSpeak").GetBoolean()
                && !v.GetProperty("transmitting").GetBoolean(), "detach -> lobby zone, cannot speak");
            await WaitClientLink(pair, link => link != null && link == lobbyLink, "link kept after detach");
            await WaitServerNoVoiceState(pair, player, "state removed after detach");

            // Reattach: the same session is reused (no new link/page, mode and settings kept).
            await server.WaitPost(() =>
            {
                second = sEntMan.SpawnEntity("MobHuman", map.GridCoords);
                sEntMan.System<MetaDataSystem>().SetEntityName(second, "Voice Second");
                sPlayerMan.SetAttachedEntity(sSession, second);
            });
            view = await WaitProxy(pair, id, v =>
                v.GetProperty("name").GetString() == "Voice Second"
                && v.GetProperty("zone").GetString() == $"map:{map.MapUid.Id}"
                && v.GetProperty("canSpeak").GetBoolean(), "same session back on the new character");
            Assert.That(view.GetProperty("mode").GetInt32(), Is.EqualTo(0));
            Assert.That(view.GetProperty("transmitting").GetBoolean(), Is.False);
            await WaitServerVoiceState(pair, second, s => s.Mode == 0 && s.Range == 2 && !s.Speaking && s.CanSpeak, "voice state on the new character (session/mode/settings kept)");
            await WaitClientLink(pair, link => link == lobbyLink, "same link after reattach");
            Assert.That((await ReadServerVoiceState(pair, player)).Found, Is.False, "old character must not keep the voice state");
        }
        finally
        {
            await server.WaitPost(() =>
            {
                if (player.Valid && sEntMan.EntityExists(player))
                    sEntMan.DeleteEntity(player);
                if (second.Valid && sEntMan.EntityExists(second))
                    sEntMan.DeleteEntity(second);
                server.CfgMan.SetCVar(VoiceCVars.Enabled, false);
            });
            await pair.RunTicksSync(5);
        }

        await pair.CleanReturnAsync();
    }

    /// <summary>
    /// The game options menu must load with the new Voice tab (checks the XAML and the options controls).
    /// </summary>
    [Test]
    public async Task OptionsMenuLoadsVoiceTab()
    {
        await using var pair = await PoolManager.GetServerClient();
        var client = pair.Client;
        var ok = false;
        var details = string.Empty;
        await client.WaitPost(() =>
        {
            var menu = new Content.Client.Options.UI.OptionsMenu();
            try
            {
                var voiceTab = menu.Tabs.GetChild(4) as Content.Client._NF.Voice.UI.VoiceTab;
                var audioTab = menu.Tabs.GetChild(3) as Content.Client.Options.UI.Tabs.AudioTab;
                var accessibilityTab = menu.Tabs.GetChild(5) as Content.Client.Options.UI.Tabs.AccessibilityTab;
                ok = voiceTab != null && audioTab != null && accessibilityTab != null && menu.Tabs.ChildCount == 9;
                details = $"children={menu.Tabs.ChildCount}, voiceTab={voiceTab != null}, audioTab={audioTab != null}, accessibilityTab={accessibilityTab != null}";
            }
            finally
            {
                menu.Dispose();
            }
        });

        Assert.That(ok, Is.True, $"Options menu did not load the Voice tab correctly: {details}");
        await pair.CleanReturnAsync();
    }
}
