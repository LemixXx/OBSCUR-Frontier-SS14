// Ported from Monolith-DS (Lua-Frontier/Monolith-DS), AGPL-3.0 - see LEGAL.md (_LuaM).
using Content.Server.Chat.Systems;
using Content.Shared.Chat;

namespace Content.Server._LuaM.Chat;

/// <summary>
/// Raised after an entity emoted into the chat, the typed emotes included.
/// </summary>
[ByRefEvent]
public readonly record struct EntityEmoteSentEvent(EntityUid Source, string Action, ChatTransmitRange Range);
