using System.Numerics;
using Content.Client.Shuttles.UI;
using Content.Shared._WG.Planets;
using Content.Shared._WG.Planets.Flight;
using Content.Shared.Shuttles.Components;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Log;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Client._WG.Planets;

/// <summary>
/// Console v2 planet flight bar: hosts <see cref="WGOrbitButton"/> in a themed panel under the
/// viewport plus ascend/descend hold buttons (the AscendZ/DescendZ pilot bits have no keybinds in
/// this fork, and a landed hull only sets down while descend is held). The bar itself never hides
/// (hidden controls get no FrameUpdate); its panel collapses to zero height away from planets.
/// </summary>
public sealed class WGPlanetOrbitBar : BoxContainer
{
    [Dependency] private IEntityManager _entMan = default!;

    private readonly SharedUserInterfaceSystem _ui;
    private readonly WGOrbitButton _orbitButton;
    private readonly PanelContainer _panel;
    private readonly BoxContainer _verticalRow;
    private readonly Button _ascendButton;
    private readonly Button _descendButton;

    private EntityUid? _console;
    private bool _ascendHeld;
    private bool _descendHeld;
    private bool _panelShown;

    public WGPlanetOrbitBar()
    {
        IoCManager.InjectDependencies(this);
        _ui = _entMan.System<SharedUserInterfaceSystem>();

        Orientation = LayoutOrientation.Vertical;
        HorizontalExpand = true;
        Margin = new Thickness(0, 4, 0, 0);

        _panel = new PanelContainer
        {
            HorizontalExpand = true,
            Visible = false,
            // Fix2: never collapse to zero height while shown; cap the grounded/orbit stack.
            MaxHeight = 240,
            PanelOverride = new StyleBoxFlat
            {
                BackgroundColor = Color.FromHex("#0B141B"),
                BorderColor = Color.FromHex("#1C2F3B"),
                BorderThickness = new Thickness(1),
            },
        };

        var content = new BoxContainer
        {
            Orientation = LayoutOrientation.Vertical,
            HorizontalExpand = true,
            Margin = new Thickness(8, 4, 8, 6),
        };

        // Accent strip, matching the other console v2 cards.
        content.AddChild(new PanelContainer
        {
            MinSize = new Vector2(0, 3),
            HorizontalExpand = true,
            Margin = new Thickness(0, 0, 0, 4),
            PanelOverride = new StyleBoxFlat(Color.FromHex("#52E0CF")),
        });

        _orbitButton = new WGOrbitButton { HorizontalExpand = true };
        content.AddChild(_orbitButton);
        StyleOrbitButton(_orbitButton);

        _verticalRow = new BoxContainer
        {
            Orientation = LayoutOrientation.Horizontal,
            HorizontalExpand = true,
            Margin = new Thickness(0, 4, 0, 0),
            Visible = false,
        };

        _ascendButton = NewVerticalButton(Loc.GetString("wg-orbit-ui2-ascend"));
        _ascendButton.OnButtonDown += _ => SendVertical(true, true);
        _ascendButton.OnButtonUp += _ => SendVertical(true, false);
        _ascendButton.OnMouseExited += _ => SendVertical(true, false);
        _verticalRow.AddChild(_ascendButton);

        _descendButton = NewVerticalButton(Loc.GetString("wg-orbit-ui2-descend"));
        _descendButton.Margin = new Thickness(6, 0, 0, 0);
        _descendButton.OnButtonDown += _ => SendVertical(false, true);
        _descendButton.OnButtonUp += _ => SendVertical(false, false);
        _descendButton.OnMouseExited += _ => SendVertical(false, false);
        _verticalRow.AddChild(_descendButton);

        content.AddChild(_verticalRow);
        _panel.AddChild(content);
        AddChild(_panel);
    }

    /// <summary>Binds the bar to the console whose interface it sits in; releases any held vertical input.</summary>
    public void SetConsole(EntityUid? console)
    {
        if (_console == console)
        {
            // UpdateState re-sends the owner on every shuttle-console state push; relaying again
            // is idempotent and keeps the child bound even if it was ever cleared separately.
            _orbitButton.SetConsole(console);
            return;
        }

        ReleaseVertical();
        _console = console;
        _orbitButton.SetConsole(console);
    }

    /// <inheritdoc/>
    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);

        if (_console is not { } console
            || !_entMan.TryGetComponent<WGConsoleOrbitTargetComponent>(console, out var target))
        {
            SetPanelShown(false, null);
            _verticalRow.Visible = false;
            ReleaseVertical();
            return;
        }

        SetPanelShown(true, target.PlanetName);

        var showVertical = target.Airborne || target.InOrbit || target.LiftoffAvailable || target.LiftoffActive;
        _verticalRow.Visible = showVertical;
        if (!showVertical)
            ReleaseVertical();
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing)
            ReleaseVertical();

        base.Dispose(disposing);
    }

    /// <summary>Shows/hides the panel with a guaranteed minimum height and a one-shot log per transition.</summary>
    private void SetPanelShown(bool shown, string? planetName)
    {
        if (_panelShown == shown)
            return;

        _panelShown = shown;
        _panel.Visible = shown;
        // A visible strip must never measure to zero height (e.g. all flight children hidden
        // for a frame while the target component is present).
        _panel.MinHeight = shown ? 38 : 0;

        if (shown)
            Log.Info($"WGPlanetOrbitBar: panel shown (planet '{planetName}').");
        else
            Log.Info("WGPlanetOrbitBar: panel hidden (no orbit target).");
    }

    private Button NewVerticalButton(string text)
    {
        var button = new Button
        {
            Text = text,
            TextAlign = Label.AlignMode.Center,
            HorizontalExpand = true,
            MinHeight = 26,
            StyleBoxOverride = new StyleBoxFlat
            {
                BackgroundColor = Color.FromHex("#0B141B"),
                BorderColor = Color.FromHex("#52E0CF"),
                BorderThickness = new Thickness(1),
                ContentMarginLeftOverride = 8,
                ContentMarginRightOverride = 8,
                ContentMarginTopOverride = 3,
                ContentMarginBottomOverride = 3,
            },
        };
        button.Label.FontColorOverride = ShuttleHudStyle.Text;
        ShuttleHudStyle.ApplyMono(button, 11);
        return button;
    }

    /// <summary>Themes the flight panel's buttons and labels to the console v2 palette; behaviour untouched.</summary>
    private static void StyleOrbitButton(Control root)
    {
        foreach (var child in root.Children)
        {
            StyleOrbitButton(child);

            switch (child)
            {
                case Button button:
                    button.HorizontalExpand = true;
                    button.MinHeight = 26;
                    button.StyleBoxOverride = new StyleBoxFlat
                    {
                        BackgroundColor = Color.FromHex("#0B141B"),
                        BorderColor = Color.FromHex("#1C2F3B"),
                        BorderThickness = new Thickness(1),
                        ContentMarginLeftOverride = 8,
                        ContentMarginRightOverride = 8,
                        ContentMarginTopOverride = 3,
                        ContentMarginBottomOverride = 3,
                    };
                    button.Label.FontColorOverride = ShuttleHudStyle.Text;
                    ShuttleHudStyle.ApplyMono(button, 11);
                    break;
                case ProgressBar bar:
                    bar.BackgroundStyleBoxOverride = new StyleBoxFlat(Color.FromHex("#14242F"));
                    break;
                case Label label:
                    ShuttleHudStyle.ApplyMono(label, 11);
                    break;
            }
        }
    }

    /// <summary>Reports one hold button's state to the server; the pilot bit is cleared again on release.</summary>
    private void SendVertical(bool ascend, bool held)
    {
        if (ascend ? _ascendHeld == held : _descendHeld == held)
            return;

        if (ascend)
            _ascendHeld = held;
        else
            _descendHeld = held;

        if (_console is not { } console)
            return;

        try
        {
            _ui.ClientSendUiMessage(console,
                ShuttleConsoleUiKey.Key,
                new WGPilotVerticalMessage(_entMan.GetNetEntity(console), ascend, held));
        }
        catch (Exception)
        {
            // The window/BUI is going away mid-release; the pilot component is removed with the
            // console session server-side, which clears the held bit with it.
        }
    }

    /// <summary>Clears both held bits (console switch, leaving a planet, disposal).</summary>
    private void ReleaseVertical()
    {
        SendVertical(true, false);
        SendVertical(false, false);
    }
}
