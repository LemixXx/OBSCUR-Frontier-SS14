using Content.Client._NF.Voice.UI;
using Content.Client.Launcher;
using Content.Client.MainMenu;
using Content.Shared._NF.CCVar;
using Content.Shared._NF.Voice;
using Content.Shared.Input;
using Robust.Client.Audio;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Client.ResourceManagement;
using Robust.Client.State;
using Robust.Client.UserInterface;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Input.Binding;
using Robust.Shared.IoC;
using Robust.Shared.Log;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Client._NF.Voice;

/// <summary>
/// Receives the proximity voice page link (issued by the server through <see cref="VoiceLinkEvent"/>),
/// shows the voice welcome window once per connection, lets the player open/reopen the microphone page
/// from the window or with a keybind and registers the overlay that shows the speaking icon above
/// characters and the local voice HUD. Other players' audio is received and played in-game through a
/// listen socket (<see cref="VoiceListenClient"/> + <see cref="VoiceAudioPlayer"/>); the browser page
/// only captures the microphone. The page is never opened automatically.
/// </summary>
public sealed class VoiceClientSystem : EntitySystem
{
    [Dependency] private readonly IConfigurationManager _cfg = default!;
    [Dependency] private readonly IAudioManager _audioManager = default!;
    [Dependency] private readonly IOverlayManager _overlayManager = default!;
    [Dependency] private readonly IEyeManager _eyeManager = default!;
    [Dependency] private readonly IPlayerManager _playerManager = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IInputManager _inputManager = default!;
    [Dependency] private readonly IResourceCache _cache = default!;
    [Dependency] private readonly IUserInterfaceManager _ui = default!;
    [Dependency] private readonly IStateManager _state = default!;

    private ISawmill _log = default!;
    private string? _url;
    // Coalesces CVar changes (the Options tab applies several at once) into one event per tick.
    private bool _settingsDirty;
    private bool _welcomeShown;
    private VoiceWelcomeWindow? _welcomeWindow;
    private VoiceListenClient? _listen;
    private VoiceAudioPlayer? _audio;
    private TtsAudioPlayer? _tts;

    /// <summary>Current voice room state (main-thread diagnostics/tests).</summary>
    internal VoiceRoomState? VoiceRoom => _listen?.Room;

    /// <summary>
    /// Last voice page link received from the server (null when the voice session is closed).
    /// </summary>
    public string? LastUrl => _url;

    /// <summary>
    /// Whether the server has already issued a voice page link for this connection.
    /// </summary>
    public bool HasVoiceUrl => !string.IsNullOrEmpty(_url);

    public override void Initialize()
    {
        base.Initialize();
        _log = Logger.GetSawmill("voice");

        SubscribeNetworkEvent<VoiceLinkEvent>(OnVoiceLink);
        SubscribeNetworkEvent<VoiceClosedEvent>(OnVoiceClosed);
        SubscribeNetworkEvent<VoiceRoomEvent>(OnVoiceRoom);
        SubscribeNetworkEvent<VoiceAudioEvent>(OnVoiceAudio);
        SubscribeNetworkEvent<TtsAudioEvent>(OnTtsAudio);
        SubscribeLocalEvent<LocalPlayerAttachedEvent>(OnLocalPlayerAttached);
        _state.OnStateChanged += OnStateChanged;

        _audio = new VoiceAudioPlayer(_audioManager, _cfg, _log);
        _tts = new TtsAudioPlayer(_audioManager, _cfg, _log);
        _listen = new VoiceListenClient();

        // Options → Voice: push volume and per-mode hearing radius changes to the server (and on to the proxy).
        _cfg.OnValueChanged(VoiceCVars.Volume, _ => _settingsDirty = true);
        _cfg.OnValueChanged(VoiceCVars.RangeQuiet, _ => _settingsDirty = true);
        _cfg.OnValueChanged(VoiceCVars.RangeNormal, _ => _settingsDirty = true);
        _cfg.OnValueChanged(VoiceCVars.RangeLoud, _ => _settingsDirty = true);
        _cfg.OnValueChanged(VoiceCVars.Enabled, OnVoiceEnabledChanged);

        CommandBinds.Builder
            .Bind(ContentKeyFunctions.VoiceRadioSlot1, InputCmdHandler.FromDelegate(
                _ => OnRadioSlot(0, true),
                _ => OnRadioSlot(0, false),
                handle: false))
            .Bind(ContentKeyFunctions.VoiceRadioSlot2, InputCmdHandler.FromDelegate(
                _ => OnRadioSlot(1, true),
                _ => OnRadioSlot(1, false),
                handle: false))
            .Register<VoiceClientSystem>();

        _overlayManager.AddOverlay(new VoiceSpeakingOverlay(
            EntityManager,
            _eyeManager,
            _playerManager,
            _timing,
            _inputManager,
            _cache,
            _state));
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _state.OnStateChanged -= OnStateChanged;
        StopListen();
        _listen?.Dispose();
        _listen = null;
        _audio?.Dispose();
        _audio = null;
        _tts?.Dispose();
        _tts = null;
        CloseWelcomeWindow();
        _overlayManager.RemoveOverlay<VoiceSpeakingOverlay>();
        CommandBinds.Unregister<VoiceClientSystem>();
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_settingsDirty)
            SendSettings();

        _audio?.Update(_listen?.Room, frameTime);
        _tts?.Update(frameTime);
    }

    /// <summary>
    /// Opens the voice page in the system browser if the server has already sent a link.
    /// </summary>
    public bool TryOpenVoicePage()
    {
        if (string.IsNullOrEmpty(_url))
            return false;

        return Open(_url);
    }

    private void OnVoiceLink(VoiceLinkEvent ev)
    {
        if (string.IsNullOrEmpty(ev.Url))
            return;

        if (ev.Url != _url)
        {
            _url = ev.Url;
            _settingsDirty = true;
        }

        // The server owns the proxy listen socket and relays the game audio over the normal
        // connection; there is no client-side WebSocket (blocked by the official engine sandbox).
        // The server may re-send the link with a new token while the page is not connected yet.
        // Never open the page automatically: just refresh the open welcome window or show it once.
        if (_welcomeWindow != null)
        {
            _welcomeWindow.UpdateState(HasVoiceUrl);
        }
        else if (!_welcomeShown && _cfg.GetCVar(VoiceCVars.Enabled))
        {
            ShowWelcome();
        }
    }

    private void OnVoiceRoom(VoiceRoomEvent ev)
    {
        if (!_cfg.GetCVar(VoiceCVars.Enabled))
            return;

        _listen?.ApplyRoom(ev);
    }

    private void OnVoiceAudio(VoiceAudioEvent ev)
    {
        if (!_cfg.GetCVar(VoiceCVars.Enabled))
            return;

        _listen?.ApplyAudio(ev.Batch);
    }

    private void OnTtsAudio(TtsAudioEvent ev)
    {
        _tts?.Enqueue(ev);
    }

    private void OnVoiceClosed(VoiceClosedEvent ev)
    {
        _url = null;
        _welcomeShown = false;
        StopListen();
        CloseWelcomeWindow();
    }

    private void OnLocalPlayerAttached(LocalPlayerAttachedEvent ev)
    {
        _settingsDirty = true;
    }

    private void OnStateChanged(StateChangedEventArgs args)
    {
        // Left the game (disconnect / main menu): allow the welcome window to show on the next join.
        if (args.NewState is MainScreen or LauncherConnecting)
        {
            _url = null;
            _welcomeShown = false;
            StopListen();
            _tts?.Stop();
            CloseWelcomeWindow();
        }
    }

    private void OnVoiceEnabledChanged(bool enabled)
    {
        if (!enabled)
        {
            StopListen();
            return;
        }

        _settingsDirty = true;
    }

    private void StopListen()
    {
        _listen?.Reset();
        _audio?.Stop();
    }

    private void ShowWelcome()
    {
        _welcomeShown = true;
        _welcomeWindow = _ui.CreateWindow<VoiceWelcomeWindow>();
        _welcomeWindow.OnConnectPressed += OnWelcomeConnectPressed;
        _welcomeWindow.OnClose += OnWelcomeClosed;
        _welcomeWindow.UpdateState(HasVoiceUrl);
        _welcomeWindow.OpenCentered();
    }

    private void OnWelcomeConnectPressed()
    {
        if (TryOpenVoicePage())
            _welcomeWindow?.Close();
        else
            _welcomeWindow?.UpdateState(HasVoiceUrl);
    }

    private void OnWelcomeClosed()
    {
        CloseWelcomeWindow();
    }

    private void CloseWelcomeWindow()
    {
        if (_welcomeWindow == null)
            return;

        _welcomeWindow.OnConnectPressed -= OnWelcomeConnectPressed;
        _welcomeWindow.OnClose -= OnWelcomeClosed;
        _welcomeWindow.Dispose();
        _welcomeWindow = null;
    }

    /// <summary>
    /// Sends the current Options → Voice settings to the server (at most once per tick, so applying several
    /// options at once results in one event with the final values). Values are clamped to <see cref="VoiceLimits"/>;
    /// the server clamps them again and forwards them to the voice proxy.
    /// </summary>
    private void SendSettings()
    {
        if (_playerManager.LocalEntity is not { Valid: true })
            return;

        _settingsDirty = false;
        var volume = Math.Clamp(_cfg.GetCVar(VoiceCVars.Volume), VoiceLimits.MinVolume, VoiceLimits.MaxVolume);
        var quiet = VoiceLimits.ClampRange(0, _cfg.GetCVar(VoiceCVars.RangeQuiet));
        var normal = VoiceLimits.ClampRange(1, _cfg.GetCVar(VoiceCVars.RangeNormal));
        var loud = VoiceLimits.ClampRange(2, _cfg.GetCVar(VoiceCVars.RangeLoud));
        _log.Debug($"Sending voice settings: volume={volume:0.00} ranges={quiet}/{normal}/{loud}");
        RaiseNetworkEvent(new VoiceSettingsEvent(volume, quiet, normal, loud));
    }

    /// <summary>
    /// Voice-radio slot keys (slot 0 = A/CapsLock by default, slot 1 = B, default key A).
    /// CapsLock is not a keybind modifier in the input manager, so slot 2 ("CapsLock+A") is checked
    /// here: the press only counts while CapsLock is currently down. The server re-validates the slot
    /// (channel assigned, PDA carried, character alive) before transmitting.
    /// </summary>
    private void OnRadioSlot(int slot, bool active)
    {
        if (slot == 1 && active && !_inputManager.IsKeyDown(Keyboard.Key.CapsLock))
            return;

        if (_playerManager.LocalEntity is not { Valid: true })
            return;

        RaiseNetworkEvent(new VoiceRadioSlotEvent(slot, active));
    }

    private bool Open(string url)
    {
        try
        {
            IoCManager.Resolve<IUriOpener>().OpenUri(url);
            return true;
        }
        catch (Exception e)
        {
            _log.Warning($"Could not open voice page '{url}': {e.Message}");
            return false;
        }
    }
}
