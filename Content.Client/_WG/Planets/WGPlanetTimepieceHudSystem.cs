using System.Numerics;
using Content.Shared.GameTicking;
using Content.Shared._WG.Planets;
using Robust.Client.Player;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Player;

namespace Content.Client._WG.Planets;

/// <summary>Shows the planet's local time and weather to anyone standing on a planet.</summary>
public sealed partial class WGPlanetTimepieceHudSystem : EntitySystem
{
    private const float RefreshInterval = 0.25f;

    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private IUserInterfaceManager _ui = default!;
    [Dependency] private IResourceCache _resources = default!;
    [Dependency] private Robust.Shared.Configuration.IConfigurationManager _luamCfg = default!; // LuaM

    // Null until Initialize creates it; every public getter below must stay safe before that.
    private WGPlanetTimepieceHud? _hud;
    private float _untilRefresh;
    private bool _active;

    public bool HudVisible => _hud?.Visible ?? false;
    public string DisplayedPlanet => _hud?.PlanetText ?? string.Empty;
    public string DisplayedTime => _hud?.TimeText ?? string.Empty;
    public string DisplayedWeather => _hud?.WeatherText ?? string.Empty;
    public string DisplayedClimate => _hud?.ClimateText ?? string.Empty;
    public string DisplayedHere => _hud?.HereText ?? string.Empty;
    public string DisplayedFeel => _hud?.FeelText ?? string.Empty;
    public float HudWidth => _hud is { } hud ? MathF.Max(hud.Width, WGPlanetTimepieceHud.PanelWidth) : WGPlanetTimepieceHud.PanelWidth;
    public Control Hud => _hud!;

    public override void Initialize()
    {
        UpdatesOutsidePrediction = true;
        base.Initialize();

        _hud = new WGPlanetTimepieceHud(_resources)
        {
            Visible = false,
        };
        _ui.PopupRoot.AddChild(_hud);
        LayoutContainer.SetAnchorPreset(_hud, LayoutContainer.LayoutPreset.TopLeft);
        _hud.Dragged += OnHudDragged; // LuaM

        SubscribeLocalEvent<WGPlanetEnvironmentComponent, AfterAutoHandleStateEvent>(OnEnvironmentState);
        SubscribeLocalEvent<LocalPlayerAttachedEvent>(OnPlayerAttached);
        SubscribeLocalEvent<LocalPlayerDetachedEvent>(OnPlayerDetached);
        SubscribeNetworkEvent<RoundRestartCleanupEvent>(OnRoundRestart);
    }

    private void OnHudDragged(Vector2 pos)
    {
        _luamCfg.SetCVar(Content.Shared._LuaM.CCVar.LuaMCVars.PlanetClockPosition, $"{pos.X:0},{pos.Y:0}"); // LuaM
    }

    public override void Shutdown()
    {
        if (_hud is { } hud)
        {
            hud.Dragged -= OnHudDragged;
            hud.Orphan();
        }
        base.Shutdown();
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        _untilRefresh -= frameTime;
        if (_untilRefresh > 0f)
            return;

        _untilRefresh = RefreshInterval;
        RefreshLocalVisibility();
        ApplyVisibility();
        if (!_active)
            return;
        PositionHud();
        if (_player.LocalEntity is not { } player || !IsOnPlanet(player))
        {
            SetActive(false);
            return;
        }

        RefreshReadout();
    }

    private void OnEnvironmentState(Entity<WGPlanetEnvironmentComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        if (!_active ||
            _player.LocalEntity is not { } player ||
            !TryComp(player, out TransformComponent? xform) ||
            xform.MapUid != ent.Owner)
        {
            return;
        }

        RefreshReadout();
    }

    private void OnPlayerAttached(LocalPlayerAttachedEvent args)
    {
        RefreshVisibility(args.Entity);
    }

    private void OnPlayerDetached(LocalPlayerDetachedEvent args)
    {
        SetActive(false);
    }

    private void OnRoundRestart(RoundRestartCleanupEvent args)
    {
        SetActive(false);
    }

    private void RefreshLocalVisibility()
    {
        if (_player.LocalEntity is { } player)
            RefreshVisibility(player);
        else
            SetActive(false);
    }

    private void RefreshVisibility(EntityUid player)
    {
        if (player != _player.LocalEntity)
            return;

        SetActive(IsOnPlanet(player));
    }

    private bool IsOnPlanet(EntityUid player)
    {
        return TryComp(player, out TransformComponent? xform) && HasComp<WGPlanetEnvironmentComponent>(xform.MapUid);
    }

    private void SetActive(bool active)
    {
        if (_active == active)
            return;
        _active = active;
        ApplyVisibility();
        _untilRefresh = 0f;

        if (active)
            RefreshReadout();
    }

    /// <summary>Shows the panel while the local player stands on a planet.</summary>
    private void ApplyVisibility()
    {
        if (_hud != null)
            _hud.Visible = _active;
    }

    private void PositionHud()
    {
        if (_hud is not { } hud)
            return;

        var size = new Vector2(
            MathF.Max(hud.Width, WGPlanetTimepieceHud.PanelWidth),
            MathF.Max(hud.Height, WGPlanetTimepieceHud.PanelHeight));
        // LuaM-start: a spot the player dragged it to wins over the default corner
        if (hud.Dragging)
            return;

        var saved = _luamCfg.GetCVar(Content.Shared._LuaM.CCVar.LuaMCVars.PlanetClockPosition).Split(',');
        if (saved.Length == 2 && float.TryParse(saved[0], System.Globalization.CultureInfo.InvariantCulture, out var x)
            && float.TryParse(saved[1], System.Globalization.CultureInfo.InvariantCulture, out var y))
        {
            var room = Vector2.Max(Vector2.Zero, _ui.PopupRoot.Size - size);
            LayoutContainer.SetPosition(hud, Vector2.Clamp(new Vector2(x, y), Vector2.Zero, room));
            return;
        }
        // LuaM-end
        LayoutContainer.SetPosition(hud, WGHudPlacement.Place(_ui, size));
    }

    private void RefreshReadout()
    {
        if (_hud is not { } hud)
            return;

        if (!_active ||
            _player.LocalEntity is not { } player ||
            !TryComp(player, out TransformComponent? xform) ||
            xform.MapUid is not { } map ||
            !TryComp<WGPlanetEnvironmentComponent>(map, out var environment))
        {
            hud.SetReadout(Loc.GetString("wg-planet-timepiece-no-signal"), "--:--", string.Empty);
            hud.SetThermal(string.Empty, string.Empty, Color.White);
            return;
        }

        hud.SetThermal(string.Empty, string.Empty, Color.White); // LuaM: строка тепла тела из модуля Warmth не переносится

        var hours = environment.MinuteOfDay / 60;
        var minutes = environment.MinuteOfDay % 60;
        hud.SetReadout(environment.PlanetName, $"{hours:00}:{minutes:00}", environment.Weather,
            ClimateText(environment), environment.Season != null ? environment.SeasonColor : null);
    }

    /// <summary>The season and outdoor temperature line; either half is left out when the world has none.</summary>
    public string ClimateText(WGPlanetEnvironmentComponent environment)
    {
        var temperature = environment.TemperatureCelsius is { } celsius
            ? Loc.GetString("wg-planet-temperature-outside", ("celsius", celsius))
            : null;
        var season = environment.Season is { } name ? Loc.GetString(name) : null;
        if (season != null && temperature != null)
            return Loc.GetString("wg-planet-timepiece-climate", ("season", season), ("temperature", temperature));
        return season ?? temperature ?? string.Empty;
    }
}
