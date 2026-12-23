/*
 * LuaCorp - This file is licensed under AGPLv3
 * Copyright (c) 2026 LuaCorp Contributors
 * See AGPLv3.txt for details.
 */
// Ported from Monolith-DS (Lua-Frontier/Monolith-DS), AGPL-3.0 - see LEGAL.md (_LuaM).
using Content.Shared._Goobstation.Sandevistan;
using Content.Shared._LuaM.Cyberware;
using Robust.Client.Graphics;

namespace Content.Client._LuaM.Cyberware;

public sealed partial class CyberpsychosisGlitchSystem : EntitySystem
{
    [Dependency] private IOverlayManager _overlays = default!;

    private CyberpsychosisGlitchOverlay _screen = default!;
    private SandevistanTrailOverlay _trail = default!;

    public override void Initialize()
    {
        base.Initialize();
        _screen = new CyberpsychosisGlitchOverlay();
        _trail = new SandevistanTrailOverlay();
        _overlays.AddOverlay(_screen);
        _overlays.AddOverlay(_trail);
        SubscribeLocalEvent<CyberpsychosisGlitchComponent, ComponentShutdown>(OnPsychosisShutdown);
        SubscribeLocalEvent<SandevistanGlitchComponent, ComponentShutdown>(OnShutdown);
    }

    private void OnPsychosisShutdown(Entity<CyberpsychosisGlitchComponent> ent, ref ComponentShutdown args)
    {
        _screen.FadeOut(ent.Owner, ent.Comp.Intensity);
    }

    private void OnShutdown(Entity<SandevistanGlitchComponent> ent, ref ComponentShutdown args)
    {
        _screen.FadeOut(ent.Owner, ent.Comp.Intensity);
        _trail.Remove(ent.Owner);
    }

    public override void Shutdown()
    {
        _overlays.RemoveOverlay(_trail);
        _overlays.RemoveOverlay(_screen);
        _trail.Dispose();
        _screen.Dispose();
        base.Shutdown();
    }
}
