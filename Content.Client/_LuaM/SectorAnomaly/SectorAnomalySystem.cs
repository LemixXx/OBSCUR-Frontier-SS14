using Content.Shared._LuaM.SectorAnomaly;
using Content.Shared.CCVar;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Configuration;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.Client._LuaM.SectorAnomaly;

/// <summary>
/// OBSCUR adaptation of the Monolith-DS sector anomaly client: this fork has no
/// _FarHorizons star system, _CE ZLevels or _Scp vignette, so the backdrop parallax,
/// star-light and vignette handling of the donor are dropped. Kept: darkness overlay
/// fade, brightness ambient-light lerp and anomaly music with the ambient volume slider.
/// </summary>
public sealed partial class SectorAnomalySystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IOverlayManager _overlays = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private IPrototypeManager _prototype = default!;
    [Dependency] private SharedAudioSystem _audio = default!;

    private const float FadeTime = 8f;
    private const float MusicFadeVolume = 32f;

    private SectorDarknessOverlay _darkness = default!;
    private int _sources;

    private Anomaly _anomaly;
    private EntityUid? _map;
    private float _strength;

    private EntityUid? _music;
    private float _musicVolume;
    private float _sliderVolume;

    private Color _ambientColor;
    private Color _baseAmbient;

    public override void Initialize()
    {
        base.Initialize();

        _darkness = new SectorDarknessOverlay(_prototype);

        SubscribeLocalEvent<SectorDarknessComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<SectorDarknessComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<SectorBrightnessComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<SectorBrightnessComponent, ComponentShutdown>(OnShutdown);
        Subs.CVar(_cfg, CCVars.AmbientMusicVolume, OnMusicVolumeChanged, true);
    }

    public override void Shutdown()
    {
        base.Shutdown();

        _overlays.RemoveOverlay(_darkness);
    }

    private void OnStartup(EntityUid uid, IComponent component, ComponentStartup args)
    {
        _sources++;
    }

    private void OnShutdown(EntityUid uid, IComponent component, ComponentShutdown args)
    {
        _sources--;
    }

    private void OnMusicVolumeChanged(float value)
    {
        _sliderVolume = SharedAudioSystem.GainToVolume(value);
        UpdateMusicVolume();
    }

    private void UpdateMusicVolume()
    {
        if (TryComp<AudioComponent>(_music, out var audio))
            _audio.SetVolume(_music, GetMusicVolume(), audio);
    }

    public override void FrameUpdate(float frameTime)
    {
        if (_sources == 0 && _anomaly == Anomaly.None)
            return;

        var map = _player.LocalEntity is { } local ? CompOrNull<TransformComponent>(local)?.MapUid ?? _map : null;
        var target = GetAnomaly(map);

        if (target != _anomaly && (_anomaly == Anomaly.None || _strength <= 0f || map != _map))
            Switch(target, map);

        var goal = _anomaly != Anomaly.None && _anomaly == target ? 1f : 0f;
        if (_strength == goal)
            return;

        _strength = goal > _strength
            ? MathF.Min(1f, _strength + frameTime / FadeTime)
            : MathF.Max(0f, _strength - frameTime / FadeTime);

        Apply();
    }

    private Anomaly GetAnomaly(EntityUid? map)
    {
        if (HasComp<SectorDarknessComponent>(map))
            return Anomaly.Darkness;

        return HasComp<SectorBrightnessComponent>(map) ? Anomaly.Brightness : Anomaly.None;
    }

    private void Switch(Anomaly anomaly, EntityUid? map)
    {
        if (_anomaly != Anomaly.None)
        {
            _strength = 0f;
            Apply();

            _music = _audio.Stop(_music);
            _overlays.RemoveOverlay(_darkness);
        }

        _anomaly = anomaly;
        _map = map;
        _darkness.Map = map;

        switch (anomaly)
        {
            case Anomaly.Darkness:
                _overlays.AddOverlay(_darkness);
                StartMusic(Comp<SectorDarknessComponent>(map!.Value).Music);
                break;
            case Anomaly.Brightness:
                var brightness = Comp<SectorBrightnessComponent>(map!.Value);
                _ambientColor = brightness.AmbientColor;
                _baseAmbient = CompOrNull<MapLightComponent>(map)?.AmbientLightColor ?? MapLightComponent.DefaultColor;
                StartMusic(brightness.Music);
                break;
            default:
                return;
        }
    }

    private void StartMusic(SoundSpecifier? music)
    {
        if (music == null)
            return;

        _musicVolume = music.Params.Volume;
        _music = _audio.PlayGlobal(music, Filter.Local(), false, music.Params.WithLoop(true).WithVolume(GetMusicVolume()))?.Entity;
    }

    private float GetMusicVolume()
    {
        return _musicVolume + _sliderVolume - MusicFadeVolume * (1f - _strength);
    }

    private void Apply()
    {
        _darkness.Strength = _strength;

        UpdateMusicVolume();

        if (_anomaly == Anomaly.Brightness && TryComp(_map, out MapLightComponent? light))
            light.AmbientLightColor = Color.InterpolateBetween(_baseAmbient, _ambientColor, _strength);
    }

    private enum Anomaly : byte
    {
        None,
        Darkness,
        Brightness,
    }
}
