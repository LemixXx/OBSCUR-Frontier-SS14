// Ported from Monolith-DS (Lua-Frontier/Monolith-DS), AGPL-3.0 - see LEGAL.md (_LuaM).
// Frontier adaptation: only the radio-key CVar is kept (chat phrases/emote panel not ported).
using Robust.Shared.Configuration;

namespace Content.Shared._LuaM.Chat;

[CVarDefs]
public sealed class ChatPhrasesCVars
{
    public static readonly CVarDef<string> RadioKeyOverrides =
        CVarDef.Create("luam.radio_key_overrides", string.Empty, CVar.CLIENTONLY | CVar.ARCHIVE);
}
