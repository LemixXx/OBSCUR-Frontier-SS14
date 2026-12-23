using System.Linq;
using System.Numerics;
using Content.Client.Gameplay;
using Content.Client.Stylesheets;
using Content.Shared._NF.Voice;
using Content.Shared.Input;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Client.ResourceManagement;
using Robust.Client.State;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Enums;
using Robust.Shared.GameObjects;
using Robust.Shared.Timing;
using Robust.Shared.Utility;
using Robust.Shared.Maths;

namespace Content.Client._NF.Voice;

/// <summary>
/// Draws a coloured voice indicator directly above every character that is transmitting voice right
/// now (<see cref="VoiceStateComponent.Speaking"/>): purple for quiet, green for normal, red for loud.
/// The indicator is a translucent halo with a brighter inner circle that pulses in time with the
/// microphone loudness (<see cref="VoiceStateComponent.VoiceLevel"/>). Also draws a compact voice
/// status line for the local player.
/// </summary>
public sealed class VoiceSpeakingOverlay : Overlay
{
    private static readonly string[] ModeNames = ["Тихо", "Средне", "Громко"];

    private static readonly Color QuietColor = Color.FromHex("#b678ff");
    private static readonly Color NormalColor = Color.FromHex("#4be3a1");
    private static readonly Color LoudColor = Color.FromHex("#ff5a5a");
    private static readonly Color RadioColor = Color.FromHex("#ffb020");

    private static readonly Color HudBackground = new(0.05f, 0.07f, 0.12f, 0.72f);
    private static readonly Color HudText = Color.White;
    private static readonly Color LiveColor = Color.FromHex("#4be3a1");
    private static readonly Color MutedColor = Color.FromHex("#ff7a7a");
    private static readonly Color WarnColor = Color.FromHex("#ffb347");
    private static readonly Color IdleColor = Color.FromHex("#8fb7ff");

    private readonly IEntityManager _entMan;
    private readonly IEyeManager _eye;
    private readonly IPlayerManager _player;
    private readonly IGameTiming _timing;
    private readonly IInputManager _input;
    private readonly IStateManager _state;
    private readonly Font _font;
    private readonly Dictionary<EntityUid, float> _smoothedLevels = new();
    private TimeSpan _lastDrawTime;

    public override OverlaySpace Space => OverlaySpace.ScreenSpace;

    public VoiceSpeakingOverlay(
        IEntityManager entMan,
        IEyeManager eye,
        IPlayerManager player,
        IGameTiming timing,
        IInputManager input,
        IResourceCache cache,
        IStateManager state)
    {
        _entMan = entMan;
        _eye = eye;
        _player = player;
        _timing = timing;
        _input = input;
        _state = state;
        _font = cache.NotoStack(variation: "Bold", size: 11);
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        // OBSCUR: screen-space overlays also draw on the main viewport behind the lobby/editor
        // screens; never show voice marks/HUD over menu states (gameplay is unchanged).
        if (_state.CurrentState is not GameplayState)
            return;

        var screen = args.ScreenHandle;
        var uiScale = (args.ViewportControl as Control)?.UIScale ?? 1f;

        DrawSpeakingDots(in args, screen, uiScale);
        DrawLocalHud(in args, screen, uiScale);
    }

    private void DrawSpeakingDots(in OverlayDrawArgs args, DrawingHandleScreen screen, float uiScale)
    {
        var now = _timing.RealTime;
        var dt = Math.Clamp((float)(now - _lastDrawTime).TotalSeconds, 0f, 0.1f);
        _lastDrawTime = now;

        var spriteSys = _entMan.System<SpriteSystem>();
        var xformSys = _entMan.System<SharedTransformSystem>();
        var seen = new HashSet<EntityUid>();

        var query = _entMan.EntityQueryEnumerator<VoiceStateComponent, SpriteComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var voice, out var sprite, out var xform))
        {
            if (!voice.Speaking || xform.MapID != args.MapId || !sprite.Visible)
                continue;

            var worldPos = xformSys.GetWorldPosition(xform);
            var localBounds = spriteSys.GetLocalBounds((uid, sprite));
            if (!localBounds.Translated(worldPos).Intersects(args.WorldAABB))
                continue;

            seen.Add(uid);

            // Loudness response: attack is instant (the circle reacts on the very next frame after a
            // louder syllable arrives), release fades quickly so it flickers in time with the voice
            // and returns to its small resting size in silence.
            var target = Math.Clamp((voice.VoiceLevel - 0.02f) / 0.6f, 0f, 1f);
            if (!_smoothedLevels.TryGetValue(uid, out var level))
                level = 0f;
            if (target >= level)
            {
                level = target;
            }
            else
            {
                level += (target - level) * (1f - MathF.Exp(-dt * 20f));
                if (level < 0.001f)
                    level = 0f;
            }
            _smoothedLevels[uid] = level;

            // Anchor above the head using the sprite bounds (the physics AABB is only the small
            // collision box at the feet). Using both screen-space corners keeps it correct at any zoom.
            var cornerA = _eye.WorldToScreen(worldPos + localBounds.TopLeft);
            var cornerB = _eye.WorldToScreen(worldPos + localBounds.BottomRight);
            // Centered above the character's head (midpoint of the sprite bounds).
            var centerX = (cornerA.X + cornerB.X) * 0.5f;
            var topY = MathF.Min(cornerA.Y, cornerB.Y);

            var color = !string.IsNullOrEmpty(voice.TxChannel)
                ? RadioColor
                : Math.Clamp(voice.Mode, 0, ModeNames.Length - 1) switch
                {
                    0 => QuietColor,
                    1 => NormalColor,
                    _ => LoudColor,
                };

            var outerRadius = 9.5f * uiScale;
            // Empty space between the halo and the top of the sprite, so the icon floats above the head.
            var gap = 8f * uiScale;
            var center = new Vector2(centerX, topY - outerRadius - gap);

            // Soft translucent halo, no outline.
            screen.DrawCircle(center, outerRadius, color.WithAlpha(0.30f + 0.22f * level));

            // Brighter inner circle that grows and shrinks with the microphone loudness.
            var innerRadius = (2.8f + 5.6f * level) * uiScale;
            screen.DrawCircle(center, innerRadius, color.WithAlpha(0.95f));
        }

        // Drop smoothing state for players that stopped speaking or left.
        if (seen.Count == 0)
        {
            _smoothedLevels.Clear();
        }
        else if (_smoothedLevels.Count > seen.Count)
        {
            foreach (var id in _smoothedLevels.Keys.ToArray())
            {
                if (!seen.Contains(id))
                    _smoothedLevels.Remove(id);
            }
        }
    }

    private void DrawLocalHud(in OverlayDrawArgs args, DrawingHandleScreen screen, float uiScale)
    {
        if (_player.LocalEntity is not { Valid: true } local || !_entMan.TryGetComponent<VoiceStateComponent>(local, out var voice))
            return;

        var modeIdx = Math.Clamp(voice.Mode, 0, ModeNames.Length - 1);
        var modeName = voice.Range > 0 ? $"{ModeNames[modeIdx]} ({voice.Range} м)" : ModeNames[modeIdx];
        var pttKey = _input.GetKeyFunctionButtonString(ContentKeyFunctions.VoicePushToTalk);
        string text;
        Color dot;
        if (!voice.CanSpeak)
        {
            text = "ГОЛОС · только приём";
            dot = MutedColor;
        }
        else if (voice.Speaking && !string.IsNullOrEmpty(voice.TxChannel))
        {
            text = !string.IsNullOrEmpty(voice.TxChannelName)
                ? $"РАЦИЯ · {voice.TxChannelName} · В ЭФИРЕ"
                : "РАЦИЯ · В ЭФИРЕ";
            dot = RadioColor;
        }
        else if (voice.Speaking)
        {
            text = $"В ЭФИРЕ · {modeName}";
            dot = modeIdx switch
            {
                0 => QuietColor,
                1 => NormalColor,
                _ => LoudColor,
            };
        }
        else if (!voice.Connected)
        {
            text = $"ГОЛОС · {modeName} · микрофон не подключён (Options → Voice)";
            dot = WarnColor;
        }
        else
        {
            text = $"ГОЛОС · {modeName} · удерживайте {pttKey}";
            dot = IdleColor;
        }

        var textScale = uiScale;
        var textSize = screen.GetDimensions(_font, text, textScale);
        var padX = 12f * uiScale;
        var padY = 6f * uiScale;
        var dotRadius = 4f * uiScale;
        var dotGap = 8f * uiScale;
        var boxW = padX * 2 + dotRadius * 2 + dotGap + textSize.X;
        var boxH = padY * 2 + textSize.Y;

        var bounds = args.ViewportBounds;
        var x = bounds.Left + (bounds.Width - boxW) * 0.5f;
        var y = bounds.Bottom - boxH - 14f * uiScale;
        var box = new UIBox2(x, y, x + boxW, y + boxH);

        screen.DrawRect(box, HudBackground);
        screen.DrawCircle(new Vector2(x + padX + dotRadius, y + boxH * 0.5f), dotRadius, dot);
        screen.DrawString(
            _font,
            new Vector2(x + padX + dotRadius * 2 + dotGap, y + padY),
            text,
            textScale,
            HudText);
    }
}
