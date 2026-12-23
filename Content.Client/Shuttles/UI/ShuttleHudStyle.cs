using System.Numerics;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.IoC;
using Robust.Shared.Maths;

namespace Content.Client.Shuttles.UI;

/// <summary>
///     OBSCUR: shared palette and card/backdrop styles for the shuttle pilot
///     console (NAV/MAP/DOCK), its radar/map controls and the drone console.
///     Console v2 palette (DESIGN.md): bg #060B10, panels #0B141B/#0E1A23,
///     borders #1C2F3B, accent #52E0CF, warning #FFBE55, danger #FF6464,
///     success #66E88F, text #E8F4F8, muted #8098A8. Kept in one place so
///     the screens cannot drift into different themes.
/// </summary>
public static class ShuttleHudStyle
{
    /// <summary>Window background: near-black blue-graphite (DESIGN #060B10).</summary>
    public static readonly Color Background = Color.FromHex("#060B10");

    /// <summary>Card fill, slightly translucent over the window.</summary>
    public static readonly Color Card = new Color(11, 20, 27, 238);

    /// <summary>Lighter nested-card fill.</summary>
    public static readonly Color CardAlt = new Color(14, 26, 35, 238);

    /// <summary>Card border: 1px frames (DESIGN #1C2F3B).</summary>
    public static readonly Color Border = Color.FromHex("#1C2F3B");

    /// <summary>Secondary border for label backdrops.</summary>
    public static readonly Color BorderDim = Color.FromHex("#14242F");

    /// <summary>Strong accent border for floating chips.</summary>
    public static readonly Color BorderAccent = Color.FromHex("#52E0CF");

    /// <summary>Primary accent: accent bars, active tab, own ship, selection.</summary>
    public static readonly Color Primary = Color.FromHex("#52E0CF");

    /// <summary>Dim accent: chip borders, secondary accent elements.</summary>
    public static readonly Color PrimaryDim = Color.FromHex("#2E8B84");

    /// <summary>Bright accent: highlights, active labels, selected objects.</summary>
    public static readonly Color Accent = Color.FromHex("#52E0CF");

    /// <summary>Secondary accent (same family as the main HUD accent).</summary>
    public static readonly Color Teal = Color.FromHex("#52E0CF");

    /// <summary>Light accent for section headers on dark cards.</summary>
    public static readonly Color AccentLight = Color.FromHex("#8CEDE2");

    /// <summary>Energy / ally blue.</summary>
    public static readonly Color Blue = Color.FromHex("#4AA3E0");

    /// <summary>Amber: ballistic weapons, stations, autopilot course, warnings.</summary>
    public static readonly Color Gold = Color.FromHex("#FFBE55");

    /// <summary>Success green: ready weapons, link, selected target.</summary>
    public static readonly Color Ok = Color.FromHex("#66E88F");

    /// <summary>Caution amber: arriving FTL, weapons panel, warnings.</summary>
    public static readonly Color Warning = Color.FromHex("#FFBE55");

    /// <summary>Danger red: missiles, hostile contacts, failures.</summary>
    public static readonly Color Danger = Color.FromHex("#FF6464");

    /// <summary>Default readout text.</summary>
    public static readonly Color Text = Color.FromHex("#E8F4F8");

    /// <summary>Secondary text for small HUD labels.</summary>
    public static readonly Color TextDim = Color.FromHex("#8098A8");

    /// <summary>Inactive muted grey-blue, for the quietest annotations and disabled rows.</summary>
    public static readonly Color Muted = Color.FromHex("#5F7889");

    /// <summary>Translucent dark fill behind map labels.</summary>
    public static readonly Color LabelBackdrop = new Color(6, 11, 16, 200);

    private static IResourceCache? _resourceCache;
    private static FontResource? _monoResource;
    private static readonly Dictionary<int, Font> MonoFontCache = new();

    /// <summary>PT Mono font used for the main HUD captions/readouts.</summary>
    public static Font MonoFont(int size = 11)
    {
        var resourceCache = IoCManager.Resolve<IResourceCache>();
        if (!ReferenceEquals(resourceCache, _resourceCache))
        {
            // IoC was reinitialised (e.g. a fresh test client): drop stale font handles.
            _resourceCache = resourceCache;
            _monoResource = null;
            MonoFontCache.Clear();
        }

        if (MonoFontCache.TryGetValue(size, out var cached))
            return cached;

        _monoResource ??= _resourceCache!.GetResource<FontResource>("/Fonts/_LuaM/PTMono/PTM55FT.ttf");
        var font = new VectorFont(_monoResource, Math.Max(1, size));
        MonoFontCache[size] = font;
        return font;
    }

    /// <summary>Applies PT Mono to a label's or button's text.</summary>
    public static void ApplyMono(Control control, int size = 11)
    {
        var font = MonoFont(size);
        switch (control)
        {
            case Label label:
                label.FontOverride = font;
                break;
            case Button button:
                button.Label.FontOverride = font;
                break;
        }
    }

    /// <summary>Style for a standard console card.</summary>
    public static StyleBoxFlat CardStyle(bool alt = false)
    {
        return new StyleBoxFlat
        {
            BackgroundColor = alt ? CardAlt : Card,
            BorderColor = Border,
            BorderThickness = new Thickness(1),
            ContentMarginLeftOverride = 6,
            ContentMarginRightOverride = 6,
            ContentMarginTopOverride = 4,
            ContentMarginBottomOverride = 4,
        };
    }

    /// <summary>Style for small floating chips (dock buttons, HUD labels): dark indigo, dim-red border.</summary>
    public static StyleBoxFlat ChipStyle()
    {
        return new StyleBoxFlat
        {
            BackgroundColor = LabelBackdrop,
            BorderColor = BorderAccent,
            BorderThickness = new Thickness(1),
            ContentMarginLeftOverride = 6,
            ContentMarginRightOverride = 6,
            ContentMarginTopOverride = 3,
            ContentMarginBottomOverride = 3,
        };
    }

    /// <summary>Style for the thin primary-red accent bar at the top of a card.</summary>
    public static StyleBoxFlat AccentBarStyle()
    {
        return new StyleBoxFlat
        {
            BackgroundColor = Primary,
        };
    }

    /// <summary>
    ///     Draws <paramref name="text"/> at <paramref name="position"/> (top-left, in
    ///     the same pixel space the caller already uses for draw strings) over a
    ///     translucent dark backdrop with a thin wine-red border, so labels never
    ///     merge with the tactical map underneath.
    /// </summary>
    public static void DrawBackdropLabel(DrawingHandleScreen handle, Font font, Vector2 position, string text, float scale, Color color)
    {
        var dims = handle.GetDimensions(font, text, scale);
        var rect = new UIBox2(
            position.X - 4f,
            position.Y - 2f,
            position.X + dims.X + 4f,
            position.Y + dims.Y + 2f);

        handle.DrawRect(rect, LabelBackdrop);
        handle.DrawRect(rect, BorderDim, false);
        handle.DrawString(font, position, text, scale, color);
    }

    /// <summary>
    ///     Draws only the backdrop rect, horizontally centred on
    ///     <paramref name="centreTop"/> (x = centre, y = top). Use when another
    ///     control draws the actual text itself (e.g. planet scope labels) and
    ///     the backdrop just has to land underneath it.
    /// </summary>
    public static void DrawBackdropRect(DrawingHandleScreen handle, Font font, Vector2 centreTop, string text, float scale)
    {
        var dims = handle.GetDimensions(font, text, scale);
        var rect = new UIBox2(
            centreTop.X - dims.X / 2f - 4f,
            centreTop.Y - 2f,
            centreTop.X + dims.X / 2f + 4f,
            centreTop.Y + dims.Y + 2f);

        handle.DrawRect(rect, LabelBackdrop);
        handle.DrawRect(rect, BorderDim, false);
    }
}
