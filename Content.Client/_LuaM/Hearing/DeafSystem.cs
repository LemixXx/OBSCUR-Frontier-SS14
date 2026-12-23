// Ported from Monolith-DS (Lua-Frontier/Monolith-DS), AGPL-3.0 - see LEGAL.md (_LuaM).
// Frontier adaptation: berserk heart muffling is not wired in (this fork's BerserkHeartComponent
// has no MuffledSoundVolume/Progress), so only deafness affects the master gain.
using Content.Shared._LuaM.Hearing;
using Robust.Client.Audio;
using Robust.Client.Player;
using Robust.Shared;
using Robust.Shared.Configuration;

namespace Content.Client._LuaM.Hearing;

/// <summary>
/// Muffles or mutes all sound while the player's own body is deaf.
/// </summary>
public sealed partial class DeafSystem : EntitySystem
{
    [Dependency] private IAudioManager _audio = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IPlayerManager _player = default!;

    private bool _deaf;

    public override void Shutdown()
    {
        base.Shutdown();

        if (_deaf)
            Restore();
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        DeafComponent? comp = null;
        if (_player.LocalEntity is { } local)
            TryComp(local, out comp);

        // The engine sets the gain back when the window regains focus or the volume setting changes,
        // so it is held down every frame instead of only once.
        var gain = comp != null ? Math.Clamp(comp.SoundVolume, 0f, 1f) : 1f;
        if (gain < 1f)
            _audio.SetMasterGain(_cfg.GetCVar(CVars.AudioMasterVolume) * gain);
        else if (_deaf)
            Restore();

        _deaf = gain < 1f;
    }

    private void Restore()
    {
        _deaf = false;
        _audio.SetMasterGain(_cfg.GetCVar(CVars.AudioMasterVolume));
    }
}
