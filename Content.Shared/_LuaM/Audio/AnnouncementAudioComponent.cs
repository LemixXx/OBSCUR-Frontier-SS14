// SPDX-License-Identifier: AGPL-3.0-or-later
// Ported from Monolith-DS (Lua-Frontier/Monolith-DS), AGPL-3.0 - see LEGAL.md (_LuaM).
using Robust.Shared.GameStates;

namespace Content.Shared._LuaM.Audio;

[RegisterComponent, NetworkedComponent]
public sealed partial class AnnouncementAudioComponent : Component
{
    [ViewVariables]
    public float BaseVolume;
}
