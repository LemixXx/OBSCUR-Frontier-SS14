using Content.Shared._FarHorizons.CCVar;
using Content.Shared._FarHorizons.StarSystem;
using Robust.Client.Graphics;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Client._FarHorizons.StarSystem;

public sealed partial class StarSystemMapSystem : SharedStarSystemMapSystem
{
    [Dependency] private IPrototypeManager _protoMan = default!;
    [Dependency] private IOverlayManager _overlayMan = default!;
    [Dependency] private IConfigurationManager _cfg = default!;

    [Dependency] private SharedMapSystem _mapMan = default!;
    [Dependency] private ITileDefinitionManager _tileDefMan = default!;
    [Dependency] private IClyde _clyde = default!;

    // Nullable: Initialize can fail partway (overlay ctor), and Shutdown/OnStateChanged must not deref uninitialised overlays.
    private StarOverlay? _starOverlay;
    private PlanetOverlay? _planetOverlay;
    private AsteroidBeltOverlay? _beltOverlay;
    private StarLightOverlay? _starLightOverlay;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<StarSystemMapComponent, AfterAutoHandleStateEvent>(OnStateChanged);
        _starOverlay = new(EntityManager, _protoMan);
        _planetOverlay = new(EntityManager, _protoMan);
        _beltOverlay = new(EntityManager, _protoMan);
        _starLightOverlay = new(EntityManager, _mapMan, _protoMan, _overlayMan, _tileDefMan, _cfg);

        Subs.CVar(_cfg, FHCCVars.RenderStarSystem, EnsureStarSystem, true); // LuaM: unsubscribes with the system
    }

    // LuaM-start: the overlay manager outlives a reconnect; overlays left behind held the old, shut-down systems
    public override void Shutdown()
    {
        base.Shutdown();
        EnsureStarSystem(false);
    }
    // LuaM-end

    private void EnsureStarSystem(bool enabled)
    {
        if (enabled)
        {
            if (_starOverlay is { } starOverlay && !_overlayMan.HasOverlay<StarOverlay>())
                _overlayMan.AddOverlay(starOverlay);

            if (_planetOverlay is { } planetOverlay && !_overlayMan.HasOverlay<PlanetOverlay>())
                _overlayMan.AddOverlay(planetOverlay);

            if (_beltOverlay is { } beltOverlay && !_overlayMan.HasOverlay<AsteroidBeltOverlay>())
                _overlayMan.AddOverlay(beltOverlay);

            if (_starLightOverlay is { } starLightOverlay && !_overlayMan.HasOverlay<StarLightOverlay>())
                _overlayMan.AddOverlay(starLightOverlay);
        }
        else
        {
            if (_starOverlay is { } starOverlay && _overlayMan.HasOverlay<StarOverlay>())
                _overlayMan.RemoveOverlay(starOverlay);

            if (_planetOverlay is { } planetOverlay && _overlayMan.HasOverlay<PlanetOverlay>())
                _overlayMan.RemoveOverlay(planetOverlay);

            if (_beltOverlay is { } beltOverlay && _overlayMan.HasOverlay<AsteroidBeltOverlay>())
                _overlayMan.RemoveOverlay(beltOverlay);

            if (_starLightOverlay is { } starLightOverlay && _overlayMan.HasOverlay<StarLightOverlay>())
                _overlayMan.RemoveOverlay(starLightOverlay);

            _starOverlay?.ResetShader();
            _planetOverlay?.ResetShader();
            _beltOverlay?.ResetShader();
        }
    }

    private void OnStateChanged(Entity<StarSystemMapComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        ent.Comp.StarSystem = ent.Comp.System is { } system ? BuildPlanetarySystem(system, ent.Comp.Star) : null; // LuaM: Star
        _starOverlay?.ResetShader();
        _planetOverlay?.ResetShader();
        _beltOverlay?.ResetShader();
        _starLightOverlay?.ResetMemory();
    }
}
