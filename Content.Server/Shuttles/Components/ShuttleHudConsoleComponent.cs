using System.Numerics;
using Content.Shared.Shuttles.BUIStates;
using Robust.Shared.Map;

namespace Content.Server.Shuttles.Components;

/// <summary>
///     Server-only tactical-HUD state for a shuttle console: selected target, map
///     marker, BSS-sync flag and the cached sector-object scan. Created lazily by
///     <c>ShuttleConsoleSystem.Hud</c> via EnsureComp; not part of any prototype
///     and never replicated (the client only sees ShuttleHudState snapshots).
/// </summary>
[RegisterComponent]
public sealed partial class ShuttleHudConsoleComponent : Component
{
    /// <summary>Visual/server BSS-sync status toggle from the HUD (does not affect shields).</summary>
    [ViewVariables(VVAccess.ReadWrite)]
    public bool BssSync = true;

    /// <summary>Currently selected sector object (grid uid when the target sits on a grid).</summary>
    public EntityUid? SelectedTarget;

    /// <summary>Free map-position marker in map coordinates, if set.</summary>
    public Vector2? Marker;

    [ViewVariables(VVAccess.ReadWrite)]
    public bool MarkerVisible = true;

    /// <summary>Last localized autopilot denial shown to the pilot (cleared on successful engage).</summary>
    public string LastAutopilotDenial = string.Empty;

    // --- sector scan cache (rebuilt at most every HudScanInterval) ---

    public List<ShuttleHudObject> CachedObjects = new();
    public TimeSpan NextScanTime = TimeSpan.Zero;
    public EntityUid? CachedGridUid;
    public MapId CachedMapId = MapId.Nullspace;
}
