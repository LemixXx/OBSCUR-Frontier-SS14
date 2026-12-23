using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using Content.Client.Shuttles.UI;
using Content.Client.UserInterface.Controls;
using Content.Shared._NF.Autodoc;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Maths;

namespace Content.Client._NF.Autodoc;

/// <summary>
/// Autodoc control window (built in code), styled after the OBSCUR autodoc concept:
/// red-black palette, PT Mono captions, header status chip, patient card with the drawn
/// <see cref="AutodocBodyDiagram"/>, organ/implant/journal tabs in the middle, the machine's
/// internal storage on the right (store from hand, install back, take out) and a full-width
/// operation progress bar with Start/Stop at the bottom.
///
/// Interaction model: clicking an organ button, a storage "Install" button or a limb on the
/// diagram selects that operation (highlighted); the bottom Start button launches it and Stop
/// aborts. All operations still run through the server-side surgery system; the window only
/// ever sends the existing start/stop/eject messages plus the store-held message.
/// Lists are rebuilt only when the relevant part of the state actually changes.
/// </summary>
public sealed partial class AutodocWindow : FancyWindow
{
    public event Action<string, NetEntity?>? OnStartPressed;
    public event Action? OnStopPressed;
    public event Action<NetEntity?>? OnEjectPressed;
    public event Action? OnStoreHeldPressed;

    #region Palette (autodoc concept)

    private static readonly Color WindowBg = Color.FromHex("#0B0506");
    private static readonly Color PanelBg = Color.FromHex("#221010");
    private static readonly Color PanelBgAlt = Color.FromHex("#1A0E0E");
    private static readonly Color CardBg = Color.FromHex("#1C0F0F");
    private static readonly Color CardBorder = Color.FromHex("#4D2A2A");
    private static readonly Color CardBorderBright = Color.FromHex("#5E3434");
    private static readonly Color Accent = Color.FromHex("#FF4D4D");
    private static readonly Color AccentLight = Color.FromHex("#FF6B6B");
    private static readonly Color TextMain = Color.FromHex("#FFECEC");
    private static readonly Color TextSecondary = Color.FromHex("#CBB2B2");
    private static readonly Color TextMuted = Color.FromHex("#967575");
    private static readonly Color OkGreen = Color.FromHex("#58D86B");
    private static readonly Color OkGreenText = Color.FromHex("#8AF29A");
    private static readonly Color OkGreenBorder = Color.FromHex("#2F5A3A");
    private static readonly Color WarningAmber = Color.FromHex("#E0B020");
    private static readonly Color DisabledBg = Color.FromHex("#160B0B");
    private static readonly Color DisabledBorder = Color.FromHex("#3D2222");

    #endregion

    #region Persistent controls

    private readonly Label _chipLabel = new();
    private readonly PanelContainer _chipPanel = new();
    private readonly Label _machineStateLabel = new();
    private readonly Label _opsLabel = new();

    private readonly SpriteView _patientView = new()
    {
        OverrideDirection = Direction.South,
        Stretch = SpriteView.StretchMode.Fill,
        SetSize = new Vector2(72, 72),
        MinSize = new Vector2(72, 72),
        HorizontalAlignment = HAlignment.Center,
        VerticalAlignment = VAlignment.Center,
    };
    private readonly Label _patientNameLabel = new() { ClipText = true, HorizontalExpand = true };
    private readonly Label _patientMetaLabel = new() { ClipText = true, HorizontalExpand = true };
    private readonly Label _patientChipLabel = new();
    private readonly PanelContainer _patientChipPanel = new();
    private readonly AutodocBodyDiagram _diagram = new();
    private readonly Label _diagramHintLabel = new() { ClipText = true, HorizontalExpand = true };
    private readonly BoxContainer _extraPartsBox = new()
    {
        Orientation = BoxContainer.LayoutOrientation.Vertical,
        SeparationOverride = 4,
    };

    private readonly Button[] _tabButtons = new Button[3];
    private readonly Label _regionTitleLabel = new();
    private readonly Label _regionHintLabel = new() { ClipText = true, HorizontalExpand = true };
    private readonly BoxContainer _centerBox = new()
    {
        Orientation = BoxContainer.LayoutOrientation.Vertical,
        SeparationOverride = 6,
    };

    private readonly Label _storageCountLabel = new();
    private readonly Button _storeHeldButton = new();
    private readonly BoxContainer _storageBox = new()
    {
        Orientation = BoxContainer.LayoutOrientation.Vertical,
        SeparationOverride = 6,
    };
    private readonly Label _rightStatusLabel = new() { HorizontalExpand = true };
    private readonly Label _rightLogLabel = new() { HorizontalExpand = true };

    private readonly ProgressBar _progressBar = new();
    private readonly Label _progressTextLabel = new()
    {
        HorizontalAlignment = HAlignment.Center,
        VerticalAlignment = VAlignment.Center,
        MouseFilter = MouseFilterMode.Ignore,
        ClipText = true,
    };
    private readonly Label _stepInfoLabel = new() { ClipText = true };
    private readonly Button _startButton = new() { MinSize = new Vector2(104, 30) };
    private readonly Button _stopButton = new() { MinSize = new Vector2(76, 30) };

    #endregion

    private AutodocBuiState? _state;
    private string _selectedRegion = "torso";
    private int _tab;
    private NetEntity? _selectedStorageItem;
    private string? _selectedStorageName;

    private string? _pendingOperationId;
    private NetEntity? _pendingItem;
    private string? _pendingName;
    private string? _pendingSlotId;

    private string _lastSignature = string.Empty;
    private bool _forceRebuild = true;

    public AutodocWindow()
    {
        Title = Loc.GetString("autodoc-hud2-title");
        MinSize = new Vector2i(1200, 720);
        SetSize = new Vector2(1440, 840);

        var root = new PanelContainer
        {
            PanelOverride = PanelStyle(WindowBg, CardBorder),
        };

        var mainBox = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = 10,
        };
        mainBox.Margin = new Thickness(12);
        root.AddChild(mainBox);

        mainBox.AddChild(BuildHeader());
        mainBox.AddChild(BuildMiddle());
        mainBox.AddChild(BuildBottomBar());
        mainBox.AddChild(BuildFooter());

        _diagram.PartClicked += OnDiagramPartClicked;
        _startButton.OnPressed += _ => OnStartButtonPressed();
        _stopButton.OnPressed += _ => OnStopPressed?.Invoke();
        _storeHeldButton.OnPressed += _ => OnStoreHeldPressed?.Invoke();

        AddChild(root);
    }

    #region Layout construction

    private Control BuildHeader()
    {
        var panel = new PanelContainer { PanelOverride = PanelStyle(PanelBg, CardBorder) };
        var row = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            SeparationOverride = 12,
            VerticalAlignment = VAlignment.Center,
        };
        row.Margin = new Thickness(10, 6, 10, 6);

        var title = MakeLabel(Loc.GetString("autodoc-hud2-title"), AccentLight, 13, mono: true);
        row.AddChild(title);

        _chipPanel.PanelOverride = ChipStyle(OkGreenBorder, new Color(88, 216, 107, 26));
        _chipPanel.AddChild(_chipLabel);
        row.AddChild(_chipPanel);

        row.AddChild(Spacer(horizontalExpand: true));

        _machineStateLabel.MouseFilter = MouseFilterMode.Ignore;
        row.AddChild(_machineStateLabel);
        row.AddChild(_opsLabel);

        var closeButton = new Button
        {
            Text = "✕",
            MinSize = new Vector2(30, 26),
            ToolTip = Loc.GetString("autodoc-hud2-close"),
        };
        StyleButton(closeButton, ButtonVariant.Normal, disabled: false);
        closeButton.OnPressed += _ => Close();
        row.AddChild(closeButton);

        panel.AddChild(row);
        return panel;
    }

    private Control BuildMiddle()
    {
        var row = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            SeparationOverride = 10,
            VerticalExpand = true,
        };

        row.AddChild(BuildLeftColumn());
        row.AddChild(BuildCenterColumn());
        row.AddChild(BuildRightColumn());

        return row;
    }

    private Control BuildLeftColumn()
    {
        var panel = new PanelContainer
        {
            PanelOverride = PanelStyle(PanelBg, CardBorder),
            MinSize = new Vector2(396, 0),
        };

        var box = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = 8,
        };
        box.Margin = new Thickness(10);

        // Card header: ПАЦИЕНТ ...... КРЕСЛО АВТОДОКА
        var headerRow = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal };
        headerRow.AddChild(MakeLabel(Loc.GetString("autodoc-hud2-patient"), AccentLight, 11, mono: true));
        headerRow.AddChild(Spacer(horizontalExpand: true));
        headerRow.AddChild(MakeLabel(Loc.GetString("autodoc-hud2-patient-place"), TextMuted, 10, mono: true));
        box.AddChild(headerRow);

        // Patient preview + name/meta/chip.
        var patientRow = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            SeparationOverride = 12,
        };

        var spriteFrame = new PanelContainer
        {
            PanelOverride = PanelStyle(PanelBgAlt, CardBorderBright),
            MinSize = new Vector2(84, 84),
        };
        spriteFrame.AddChild(_patientView);
        patientRow.AddChild(spriteFrame);

        var info = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = 4,
            HorizontalExpand = true,
        };
        _patientMetaLabel.FontColorOverride = TextSecondary;
        _patientChipPanel.PanelOverride = ChipStyle(CardBorderBright, new Color(255, 77, 77, 20));
        _patientChipPanel.AddChild(_patientChipLabel);
        info.AddChild(_patientNameLabel);
        info.AddChild(_patientMetaLabel);
        info.AddChild(_patientChipPanel);
        patientRow.AddChild(info);
        box.AddChild(patientRow);

        // Body diagram panel.
        var diagramPanel = new PanelContainer
        {
            PanelOverride = PanelStyle(Color.FromHex("#120808"), DisabledBorder),
            VerticalExpand = true,
        };
        var diagramBox = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = 4,
        };
        diagramBox.Margin = new Thickness(6);
        diagramBox.AddChild(_diagram);
        _diagramHintLabel.FontColorOverride = TextMuted;
        diagramBox.AddChild(_diagramHintLabel);
        diagramBox.AddChild(_extraPartsBox);
        diagramPanel.AddChild(diagramBox);
        box.AddChild(diagramPanel);

        panel.AddChild(box);
        return panel;
    }

    private Control BuildCenterColumn()
    {
        var panel = new PanelContainer
        {
            PanelOverride = PanelStyle(PanelBg, CardBorder),
            HorizontalExpand = true,
            VerticalExpand = true,
        };

        var box = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = 8,
        };
        box.Margin = new Thickness(10);

        var tabsRow = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            SeparationOverride = 6,
        };
        var tabKeys = new[] { "autodoc-hud2-tab-organs", "autodoc-hud2-tab-implants", "autodoc-hud2-tab-journal" };
        for (var i = 0; i < _tabButtons.Length; i++)
        {
            var index = i;
            var button = new Button
            {
                Text = Loc.GetString(tabKeys[i]),
                MinSize = new Vector2(150, 28),
            };
            button.OnPressed += _ =>
            {
                if (_tab != index)
                {
                    _tab = index;
                    _forceRebuild = true;
                    if (_state != null)
                        RebuildDynamic(_state);
                }
            };
            _tabButtons[i] = button;
            tabsRow.AddChild(button);
        }
        box.AddChild(tabsRow);

        // Selected part header (title + hint).
        var partHeader = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            SeparationOverride = 8,
            VerticalAlignment = VAlignment.Center,
        };
        var dot = MakeLabel("◉", AccentLight, 13, mono: true);
        partHeader.AddChild(dot);
        var partTexts = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = 2,
            HorizontalExpand = true,
        };
        _regionTitleLabel.FontColorOverride = TextMain;
        _regionHintLabel.FontColorOverride = TextMuted;
        partTexts.AddChild(_regionTitleLabel);
        partTexts.AddChild(_regionHintLabel);
        partHeader.AddChild(partTexts);
        box.AddChild(partHeader);

        var scroll = new ScrollContainer
        {
            HScrollEnabled = false,
            HorizontalExpand = true,
            VerticalExpand = true,
        };
        scroll.AddChild(_centerBox);
        box.AddChild(scroll);

        panel.AddChild(box);
        return panel;
    }

    private Control BuildRightColumn()
    {
        var panel = new PanelContainer
        {
            PanelOverride = PanelStyle(PanelBg, CardBorder),
            MinSize = new Vector2(324, 0),
        };

        var box = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = 8,
        };
        box.Margin = new Thickness(10);

        var headerRow = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal };
        headerRow.AddChild(MakeLabel(Loc.GetString("autodoc-hud2-storage"), AccentLight, 11, mono: true));
        headerRow.AddChild(Spacer(horizontalExpand: true));
        _storageCountLabel.FontColorOverride = TextMuted;
        ShuttleHudStyle.ApplyMono(_storageCountLabel, 11);
        headerRow.AddChild(_storageCountLabel);
        box.AddChild(headerRow);

        _storeHeldButton.Text = Loc.GetString("autodoc-hud2-store-held");
        _storeHeldButton.HorizontalExpand = true;
        box.AddChild(_storeHeldButton);

        var storagePanel = new PanelContainer
        {
            PanelOverride = PanelStyle(PanelBgAlt, DisabledBorder),
            VerticalExpand = true,
        };
        var storageScroll = new ScrollContainer
        {
            HScrollEnabled = false,
            HorizontalExpand = true,
            VerticalExpand = true,
        };
        storageScroll.AddChild(_storageBox);
        storagePanel.AddChild(storageScroll);
        box.AddChild(storagePanel);

        // Status / hint + last log lines under the storage.
        var statusPanel = new PanelContainer { PanelOverride = PanelStyle(PanelBgAlt, DisabledBorder) };
        var statusBox = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = 4,
        };
        statusBox.Margin = new Thickness(8, 6, 8, 6);
        _rightStatusLabel.FontColorOverride = TextSecondary;
        statusBox.AddChild(_rightStatusLabel);
        var hint = MakeLabel(Loc.GetString("autodoc-hud2-right-hint"), TextMuted, 11);
        hint.HorizontalExpand = true;
        statusBox.AddChild(hint);
        _rightLogLabel.FontColorOverride = TextMuted;
        statusBox.AddChild(_rightLogLabel);
        statusPanel.AddChild(statusBox);
        box.AddChild(statusPanel);

        panel.AddChild(box);
        return panel;
    }

    private Control BuildBottomBar()
    {
        var panel = new PanelContainer { PanelOverride = PanelStyle(PanelBg, CardBorder) };
        var row = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            SeparationOverride = 12,
            VerticalAlignment = VAlignment.Center,
        };
        row.Margin = new Thickness(12, 8, 12, 8);

        row.AddChild(MakeLabel(Loc.GetString("autodoc-ui-progress"), TextSecondary, 12));

        _progressBar.MinValue = 0;
        _progressBar.MaxValue = 1;
        _progressBar.Value = 0;
        _progressBar.MinSize = new Vector2(0, 18);
        _progressBar.HorizontalExpand = true;
        _progressBar.MouseFilter = MouseFilterMode.Ignore;
        _progressBar.BackgroundStyleBoxOverride = PanelStyle(new Color(38, 21, 23), CardBorder);
        _progressBar.ForegroundStyleBoxOverride = new StyleBoxFlat { BackgroundColor = Accent };

        var progressHost = new PanelContainer
        {
            PanelOverride = PanelStyle(new Color(38, 21, 23), CardBorder),
            HorizontalExpand = true,
            MinSize = new Vector2(0, 20),
        };
        progressHost.AddChild(_progressBar);
        progressHost.AddChild(_progressTextLabel);
        row.AddChild(progressHost);

        _stepInfoLabel.FontColorOverride = TextMuted;
        ShuttleHudStyle.ApplyMono(_stepInfoLabel, 11);
        row.AddChild(_stepInfoLabel);

        _startButton.Text = Loc.GetString("autodoc-hud2-start");
        row.AddChild(_startButton);

        _stopButton.Text = Loc.GetString("autodoc-ui-stop");
        row.AddChild(_stopButton);

        panel.AddChild(row);
        return panel;
    }

    private Control BuildFooter()
    {
        var row = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            SeparationOverride = 16,
        };

        var hints = MakeLabel(Loc.GetString("autodoc-hud2-footer-hints"), TextMuted, 11);
        hints.HorizontalExpand = true;
        hints.ClipText = true;
        row.AddChild(hints);
        row.AddChild(MakeLabel(Loc.GetString("autodoc-hud2-footer-version"), TextMuted, 11, mono: true));

        return row;
    }

    #endregion

    #region State update

    public void UpdateState(AutodocBuiState state)
    {
        if (Disposed)
            return;

        _state = state;

        ValidateSelections(state);
        UpdatePersistent(state);
        _diagram.SetPatientState(state.BodyParts, state.HasPatient, _selectedRegion, _pendingSlotId);

        var signature = BuildSignature(state);
        if (_forceRebuild || signature != _lastSignature)
        {
            _lastSignature = signature;
            _forceRebuild = false;
            RebuildDynamic(state);
        }
    }

    /// <summary>Header, patient card, progress and bottom bar: updated on every state.</summary>
    private void UpdatePersistent(AutodocBuiState state)
    {
        // Patient preview.
        _patientView.Visible = state.HasPatient;
        if (state.HasPatient && state.PatientEntity is { } patientEntity)
            _patientView.SetEntity(patientEntity);
        else
            _patientView.SetEntity((EntityUid?) null);

        _patientNameLabel.Text = state.HasPatient
            ? state.PatientName ?? string.Empty
            : Loc.GetString("autodoc-hud2-no-patient-title");
        _patientNameLabel.FontColorOverride = state.HasPatient ? TextMain : TextMuted;

        _patientMetaLabel.Text = state.PatientMeta
            ?? (state.HasPatient ? string.Empty : Loc.GetString("autodoc-hud2-no-patient-meta"));

        var chipOk = state.Powered && state.HasPatient;
        _chipLabel.Text = chipOk
            ? Loc.GetString("autodoc-hud2-chip-ok")
            : !state.Powered
                ? Loc.GetString("autodoc-hud2-chip-no-power")
                : Loc.GetString("autodoc-hud2-chip-no-patient");
        _chipLabel.FontColorOverride = chipOk ? OkGreenText :WarningAmber;
        ShuttleHudStyle.ApplyMono(_chipLabel, 11);
        _chipPanel.PanelOverride = chipOk
            ? ChipStyle(OkGreenBorder, new Color(88, 216, 107, 26))
            : ChipStyle(Color.FromHex("#6B5416"), new Color(224, 176, 32, 22));

        _patientChipLabel.Text = state.HasPatient
            ? Loc.GetString("autodoc-hud2-patient-chip",
                ("power", Loc.GetString(state.Powered ? "autodoc-hud2-power-yes" : "autodoc-hud2-power-no")),
                ("conscious", Loc.GetString(state.PatientSleeping ? "autodoc-hud2-conscious-sleep" : "autodoc-hud2-conscious-awake")))
            : Loc.GetString("autodoc-hud2-chip-no-patient");
        _patientChipLabel.FontColorOverride = state.HasPatient && state.Powered ? OkGreenText : WarningAmber;
        ShuttleHudStyle.ApplyMono(_patientChipLabel, 11);
        _patientChipPanel.PanelOverride = state.HasPatient && state.Powered
            ? ChipStyle(OkGreenBorder, new Color(88, 216, 107, 26))
            : ChipStyle(Color.FromHex("#6B5416"), new Color(224, 176, 32, 22));

        // Header right side.
        var stateWord = state.Active
            ? state.ActiveOperationName ?? string.Empty
            : Loc.GetString("autodoc-hud2-state-idle");
        _machineStateLabel.Text = Loc.GetString("autodoc-hud2-state", ("state", stateWord));
        _machineStateLabel.FontColorOverride = TextSecondary;
        ShuttleHudStyle.ApplyMono(_machineStateLabel, 11);

        _opsLabel.Text = Loc.GetString("autodoc-hud2-operations", ("done", state.OperationsDone));
        _opsLabel.FontColorOverride = TextSecondary;
        ShuttleHudStyle.ApplyMono(_opsLabel, 11);

        // Right column status + last log lines + storage counter.
        _rightStatusLabel.Text = WrapText(
            state.StatusText
            ?? (state.Active
                ? Loc.GetString("autodoc-status-running-running", ("operation", state.ActiveOperationName ?? string.Empty))
                : Loc.GetString("autodoc-ui-idle")),
            44);
        _rightLogLabel.Text = state.LogLines.Count > 0
            ? WrapText(Loc.GetString("autodoc-hud2-log-last", ("line", state.LogLines[^1])), 44)
            : string.Empty;

        var capacity = state.StorageCapacity > 0 ? state.StorageCapacity : state.StorageItems.Count;
        _storageCountLabel.Text = $" {state.StorageItems.Count} / {capacity}";

        // Progress bar + step info.
        _progressBar.Value = state.StepProgress;
        _progressTextLabel.Text = state.Active
            ? Loc.GetString("autodoc-hud2-progress-running", ("operation", state.ActiveOperationName ?? string.Empty))
            : _pendingOperationId != null
                ? Loc.GetString("autodoc-hud2-progress-selected", ("operation", _pendingName ?? string.Empty))
                : Loc.GetString("autodoc-hud2-progress-waiting");
        _progressTextLabel.FontColorOverride = TextMain;
        ShuttleHudStyle.ApplyMono(_progressTextLabel, 11);

        _stepInfoLabel.Text = BuildStepInfo(state);

        // Start / Stop / store-held buttons.
        var startDisabledReason = GetStartDisabledReason(state);
        _startButton.Disabled = startDisabledReason != null;
        _startButton.ToolTip = startDisabledReason ?? Loc.GetString("autodoc-hud2-start-ready", ("operation", _pendingName ?? string.Empty));
        StyleButton(_startButton, ButtonVariant.Primary, _startButton.Disabled);

        _stopButton.Disabled = !state.Active;
        _stopButton.ToolTip = state.Active
            ? Loc.GetString("autodoc-hud2-stop-hint")
            : Loc.GetString("autodoc-hud2-stop-disabled");
        StyleButton(_stopButton, ButtonVariant.Normal, _stopButton.Disabled);

        _storeHeldButton.Disabled = state.Active;
        _storeHeldButton.ToolTip = state.Active
            ? Loc.GetString("autodoc-popup-busy")
            : Loc.GetString("autodoc-hud2-store-held-hint");
        StyleButton(_storeHeldButton, ButtonVariant.Normal, _storeHeldButton.Disabled);
    }

    private string BuildStepInfo(AutodocBuiState state)
    {
        if (!state.Active)
            return Loc.GetString("autodoc-hud2-step-idle");

        var operation = state.Operations.FirstOrDefault(o => o.Steps.Count > 0 && o.NextStep < o.Steps.Count
            && state.ActiveOperationId != null && o.Id == state.ActiveOperationId)
            ?? state.Operations.FirstOrDefault(o => o.Steps.Count > 0 && o.NextStep < o.Steps.Count
            && o.NextStep == state.ActiveNextStep
            && string.Equals(o.Name, state.ActiveOperationName, StringComparison.Ordinal));
        var stepIndex = state.ActiveNextStep;
        var stepCount = state.ActiveStepCount;

        string stepName;
        var secondsLeft = 0f;
        if (operation != null)
        {
            stepIndex = Math.Clamp(operation.NextStep, 0, operation.Steps.Count - 1);
            stepCount = operation.Steps.Count;
            stepName = operation.Steps[stepIndex].Name;
            for (var i = stepIndex; i < operation.Steps.Count; i++)
                secondsLeft += Math.Max(2f, operation.Steps[i].Delay * 1.5f);
            var currentDelay = Math.Max(2f, operation.Steps[stepIndex].Delay * 1.5f);
            secondsLeft -= state.StepProgress * currentDelay;
        }
        else
        {
            stepName = state.ActiveOperationName ?? string.Empty;
        }

        return Loc.GetString("autodoc-hud2-step-info",
            ("current", Math.Max(1, stepIndex + 1)),
            ("total", Math.Max(1, stepCount)),
            ("step", stepName),
            ("time", Math.Max(0, (int) Math.Ceiling(secondsLeft))));
    }

    private string? GetStartDisabledReason(AutodocBuiState state)
    {
        if (state.Active)
            return Loc.GetString("autodoc-hud2-start-reason-active");

        if (!state.HasPatient)
            return Loc.GetString("autodoc-hud2-start-reason-no-patient");

        if (!state.Powered)
            return Loc.GetString("autodoc-hud2-start-reason-no-power");

        if (_pendingOperationId == null)
            return Loc.GetString("autodoc-hud2-start-reason-no-operation");

        return null;
    }

    private void ValidateSelections(AutodocBuiState state)
    {
        if (_selectedStorageItem != null
            && state.StorageItems.All(i => i.Entity != _selectedStorageItem))
        {
            _selectedStorageItem = null;
            _selectedStorageName = null;
        }

        if (_pendingOperationId == null)
            return;

        var operationExists = state.Operations.Any(o => o.Id == _pendingOperationId && o.NextStep < o.Steps.Count);
        var itemExists = _pendingItem == null || state.StorageItems.Any(i => i.Entity == _pendingItem.Value);
        if (!operationExists || !itemExists)
            ClearPending();
    }

    private string BuildSignature(AutodocBuiState state)
    {
        var builder = new StringBuilder();
        builder.Append(state.HasPatient ? '1' : '0').Append(state.Powered ? '1' : '0')
            .Append(state.Active ? '1' : '0').Append(state.ActiveNextStep).Append('|')
            .Append(_selectedRegion).Append('|').Append(_tab).Append('|')
            .Append(_pendingOperationId).Append(',').Append(_pendingItem).Append(',').Append(_pendingSlotId).Append('|')
            .Append(_selectedStorageItem).Append('|')
            .Append(state.StatusText).Append('|').Append(state.OperationsDone).Append('|')
            .Append(state.LogLines.Count).Append('|').Append(state.LogLines.LastOrDefault()).Append('|')
            .Append(state.StorageCapacity);

        foreach (var part in state.BodyParts)
        {
            builder.Append('|').Append(part.SlotId).Append(',').Append(part.Present ? '1' : '0')
                .Append(',').Append(part.AmputateOperationId).Append(',').Append(part.AttachOperationId);
        }

        foreach (var organ in state.Organs)
        {
            builder.Append('|').Append(organ.Region).Append(',').Append(organ.SlotId).Append(',')
                .Append(organ.Present ? '1' : '0').Append(',').Append((int) organ.HealthPercent)
                .Append(',').Append(organ.ExtractOperationId).Append(',').Append(organ.InsertOperationId);
        }

        foreach (var item in state.StorageItems)
        {
            builder.Append('|').Append(item.Entity).Append(',').Append(item.Kind).Append(',')
                .Append((int) item.HealthPercent);
        }

        builder.Append('|').Append(state.ActiveOperationName).Append('|').Append(state.ActiveOperationId);
        foreach (var item in state.StorageItems)
        {
            foreach (var compatible in item.CompatibleOperationIds)
                builder.Append(',').Append(compatible);
        }
        return builder.ToString();
    }

    private static string WrapText(string text, int maxChars)
    {
        if (string.IsNullOrEmpty(text) || text.Length <= maxChars)
            return text ?? string.Empty;

        var builder = new StringBuilder();
        var lineLength = 0;
        foreach (var word in text.Split(' '))
        {
            if (lineLength > 0 && lineLength + 1 + word.Length > maxChars)
            {
                builder.Append('\n');
                lineLength = 0;
            }

            if (lineLength > 0)
                builder.Append(' ');
            builder.Append(word);
            lineLength += word.Length + 1;
        }

        return builder.ToString();
    }

    #endregion

    #region Dynamic lists (tabs / storage / extra parts)

    private void RebuildDynamic(AutodocBuiState state)
    {
        for (var i = 0; i < _tabButtons.Length; i++)
            StyleButton(_tabButtons[i], i == _tab ? ButtonVariant.Selected : ButtonVariant.Normal, disabled: false);

        UpdateRegionHeader(state);
        ClearChildren(_centerBox);
        ClearChildren(_storageBox);
        ClearChildren(_extraPartsBox);

        BuildCenter(state);
        BuildStorage(state);
        BuildExtraParts(state);

        _diagramHintLabel.Text = _pendingName != null
            ? Loc.GetString("autodoc-hud2-pending-selected", ("operation", _pendingName))
            : state.HasPatient
                ? Loc.GetString("autodoc-hud2-diagram-hint")
                : string.Empty;
    }

    private void UpdateRegionHeader(AutodocBuiState state)
    {
        switch (_tab)
        {
            case 1:
                _regionTitleLabel.Text = Loc.GetString("autodoc-hud2-tab-implants");
                _regionHintLabel.Text = Loc.GetString("autodoc-hud2-implants-hint");
                break;
            case 2:
                _regionTitleLabel.Text = Loc.GetString("autodoc-hud2-tab-journal");
                _regionHintLabel.Text = Loc.GetString("autodoc-hud2-journal-hint");
                break;
            default:
                _regionTitleLabel.Text = GetRegionDisplayName(state);
                _regionHintLabel.Text = Loc.GetString("autodoc-hud2-region-hint");
                break;
        }
    }

    private string GetRegionDisplayName(AutodocBuiState state)
    {
        var part = state.BodyParts.FirstOrDefault(p =>
            (string.Equals(_selectedRegion, "head", StringComparison.OrdinalIgnoreCase)
                && (Normalize(p.SlotId).Contains("head") || p.PartType == "Head"))
            || (string.Equals(_selectedRegion, "torso", StringComparison.OrdinalIgnoreCase)
                && (Normalize(p.SlotId).Contains("torso") || p.PartType == "Torso")));
        if (part != null && !string.IsNullOrWhiteSpace(part.Name))
            return part.Name;

        return Loc.GetString(string.Equals(_selectedRegion, "head", StringComparison.OrdinalIgnoreCase)
            ? "surgery-part-head"
            : "surgery-part-torso");
    }

    private void BuildCenter(AutodocBuiState state)
    {
        if (!state.HasPatient)
        {
            _centerBox.AddChild(MutedLabel(Loc.GetString("autodoc-hud2-no-patient-title")));
            return;
        }

        if (_tab == 2)
        {
            BuildJournal(state);
            return;
        }

        var otherOrgans = state.Organs
            .Where(o => !IsMainRegion(o.Region))
            .OrderBy(o => o.Region)
            .ThenBy(o => o.SlotId)
            .ToList();

        if (_tab == 1)
        {
            if (otherOrgans.Count == 0)
                _centerBox.AddChild(MutedLabel(Loc.GetString("autodoc-hud2-no-implants")));
            else
                foreach (var organ in otherOrgans)
                    _centerBox.AddChild(BuildOrganCard(state, organ));
            return;
        }

        var regionOrgans = state.Organs
            .Where(o => string.Equals(o.Region, _selectedRegion, StringComparison.OrdinalIgnoreCase))
            .OrderBy(o => o.SlotId)
            .ToList();

        if (regionOrgans.Count == 0)
            _centerBox.AddChild(MutedLabel(Loc.GetString("autodoc-ui-no-organs")));
        else
            foreach (var organ in regionOrgans)
                _centerBox.AddChild(BuildOrganCard(state, organ));

        if (otherOrgans.Count > 0)
        {
            var subhead = MakeLabel(Loc.GetString("autodoc-hud2-organs-other"), AccentLight, 11, mono: true);
            subhead.Margin = new Thickness(0, 4, 0, 0);
            _centerBox.AddChild(subhead);
            foreach (var organ in otherOrgans)
                _centerBox.AddChild(BuildOrganCard(state, organ));
        }
    }

    private void BuildJournal(AutodocBuiState state)
    {
        if (state.LogLines.Count == 0)
        {
            _centerBox.AddChild(MutedLabel(Loc.GetString("autodoc-hud2-journal-empty")));
            return;
        }

        foreach (var line in state.LogLines)
        {
            var label = new Label
            {
                Text = WrapText(line, 92),
                FontColorOverride = TextSecondary,
                HorizontalExpand = true,
            };
            _centerBox.AddChild(label);
        }
    }

    private PanelContainer BuildOrganCard(AutodocBuiState state, AutodocOrganSlotInfo organ)
    {
        var selected = _pendingOperationId != null
                       && (string.Equals(_pendingOperationId, organ.ExtractOperationId, StringComparison.Ordinal)
                           || string.Equals(_pendingOperationId, organ.InsertOperationId, StringComparison.Ordinal));

        var card = new PanelContainer
        {
            PanelOverride = organ.Present
                ? PanelStyle(CardBg, selected ? Accent : CardBorder)
                : PanelStyle(PanelBgAlt, selected ? Accent : DisabledBorder),
            HorizontalExpand = true,
        };

        var row = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            SeparationOverride = 8,
            VerticalAlignment = VAlignment.Center,
        };
        row.Margin = new Thickness(10, 6, 10, 6);

        // Name + sublabel on the left (expands); health bar + button fixed on the right.
        var texts = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = 2,
            HorizontalExpand = true,
        };
        var nameLabel = new Label
        {
            Text = organ.Name,
            FontColorOverride = organ.Present ? TextMain : TextMuted,
            HorizontalExpand = true,
            ClipText = true,
        };
        texts.AddChild(nameLabel);

        string subText;
        if (organ.Present)
        {
            subText = organ.HealthPercent >= 0f
                ? Loc.GetString("autodoc-hud2-organ-health", ("health", (int) Math.Round(organ.HealthPercent)))
                : Loc.GetString("autodoc-hud2-organ-present");
        }
        else
        {
            subText = Loc.GetString("autodoc-hud2-organ-empty-sub");
        }

        var subLabel = new Label
        {
            Text = subText,
            FontColorOverride = TextMuted,
            HorizontalExpand = true,
            ClipText = true,
        };
        texts.AddChild(subLabel);
        row.AddChild(texts);

        if (organ.Present && organ.HealthPercent >= 0f)
        {
            var health = Math.Clamp(organ.HealthPercent / 100f, 0f, 1f);
            var bar = new ProgressBar
            {
                MinValue = 0,
                MaxValue = 1,
                Value = health,
                MinSize = new Vector2(84, 10),
                MouseFilter = MouseFilterMode.Ignore,
                BackgroundStyleBoxOverride = PanelStyle(new Color(38, 21, 23), CardBorder),
                ForegroundStyleBoxOverride = new StyleBoxFlat { BackgroundColor = HealthBarColor(organ.HealthPercent) },
            };
            row.AddChild(bar);

            var percentLabel = MakeLabel($"{(int) Math.Round(organ.HealthPercent)}%", TextSecondary, 11, mono: true);
            percentLabel.MinSize = new Vector2(42, 0);
            row.AddChild(percentLabel);
        }

        var button = BuildOrganButton(state, organ, selected);
        row.AddChild(button);

        card.AddChild(row);
        return card;
    }

    private Button BuildOrganButton(AutodocBuiState state, AutodocOrganSlotInfo organ, bool selected)
    {
        if (organ.Present)
        {
            var operationId = organ.ExtractOperationId;
            var disabledReason = GetActionDisabledReason(state, operationId);
            var button = new Button
            {
                Text = Loc.GetString("autodoc-ui-extract"),
                MinSize = new Vector2(92, 26),
                Disabled = disabledReason != null,
                ToolTip = disabledReason ?? Loc.GetString("autodoc-hud2-extract-hint", ("organ", organ.Name)),
            };
            StyleButton(button, selected ? ButtonVariant.Selected : ButtonVariant.Normal, button.Disabled);
            if (operationId != null)
            {
                var captured = operationId;
                button.OnPressed += _ => SelectAndStart(captured, null, organ.Name, null);
            }
            return button;
        }

        var insertOperationId = organ.InsertOperationId;
        NetEntity? compatibleItem = null;
        if (insertOperationId != null)
        {
            if (_selectedStorageItem is { } selectedItem)
            {
                if (state.StorageItems.Any(i => i.Entity == selectedItem
                        && i.CompatibleOperationIds.Contains(insertOperationId)))
                {
                    compatibleItem = selectedItem;
                }
            }
            else
            {
                compatibleItem = state.StorageItems
                    .FirstOrDefault(i => i.CompatibleOperationIds.Contains(insertOperationId))?.Entity;
            }
        }

        var insertDisabledReason = GetActionDisabledReason(state, insertOperationId);
        if (insertDisabledReason == null)
        {
            if (insertOperationId == null)
                insertDisabledReason = GetNoImplantReason(state);
            else if (compatibleItem == null)
                insertDisabledReason = GetNoCompatibleReason(state, _selectedStorageItem != null);
        }

        var insertButton = new Button
        {
            Text = Loc.GetString("autodoc-ui-implant"),
            MinSize = new Vector2(92, 26),
            Disabled = insertDisabledReason != null,
            ToolTip = insertDisabledReason ?? (_selectedStorageItem != null
                ? Loc.GetString("autodoc-hud2-implant-selected", ("item", _selectedStorageName ?? string.Empty))
                : Loc.GetString("autodoc-hud2-implant-hint", ("organ", organ.Name))),
        };
        StyleButton(insertButton,
            selected ? ButtonVariant.Selected
                : insertButton.Disabled ? ButtonVariant.Normal
                : ButtonVariant.Green,
            insertButton.Disabled);
        if (insertOperationId != null)
        {
            var captured = insertOperationId;
            var capturedItem = compatibleItem;
            insertButton.OnPressed += _ => SelectAndStart(captured, capturedItem, organ.Name, null);
        }
        return insertButton;
    }

    private string? GetActionDisabledReason(AutodocBuiState state, string? operationId)
    {
        if (state.Active)
            return Loc.GetString("autodoc-hud2-reason-busy");
        if (!state.HasPatient)
            return Loc.GetString("autodoc-hud2-reason-no-patient");
        if (!state.Powered)
            return Loc.GetString("autodoc-hud2-reason-no-power");
        if (operationId == null)
            return Loc.GetString("autodoc-hud2-reason-op-unavailable");
        return null;
    }

    private string GetNoImplantReason(AutodocBuiState state)
    {
        return state.StorageItems.Any(i => i.Kind == "organ")
            ? Loc.GetString("autodoc-hud2-reason-no-compatible")
            : Loc.GetString("autodoc-hud2-reason-no-organ-storage");
    }

    private string GetNoCompatibleReason(AutodocBuiState state, bool hasSelection)
    {
        if (hasSelection)
            return Loc.GetString("autodoc-hud2-reason-no-compatible");

        return state.StorageItems.Any(i => i.Kind == "organ")
            ? Loc.GetString("autodoc-hud2-reason-no-compatible")
            : Loc.GetString("autodoc-hud2-reason-no-organ-storage");
    }

    private void BuildStorage(AutodocBuiState state)
    {
        if (state.StorageItems.Count == 0)
        {
            var emptyPanel = new PanelContainer
            {
                PanelOverride = PanelStyle(new Color(0, 0, 0, 0), DisabledBorder),
                HorizontalExpand = true,
                VerticalExpand = true,
            };
            var emptyBox = new BoxContainer
            {
                Orientation = BoxContainer.LayoutOrientation.Vertical,
                SeparationOverride = 8,
                HorizontalAlignment = HAlignment.Center,
                VerticalAlignment = VAlignment.Center,
            };
            emptyBox.Margin = new Thickness(16);

            var iconFrame = new PanelContainer
            {
                PanelOverride = PanelStyle(CardBg, CardBorderBright),
                MinSize = new Vector2(46, 46),
                HorizontalAlignment = HAlignment.Center,
            };
            var icon = MakeLabel("▤", AccentLight, 16, mono: true);
            icon.HorizontalAlignment = HAlignment.Center;
            icon.VerticalAlignment = VAlignment.Center;
            iconFrame.AddChild(icon);
            emptyBox.AddChild(iconFrame);

            var title = MakeLabel(Loc.GetString("autodoc-hud2-storage-empty-title"), TextSecondary, 12);
            title.HorizontalAlignment = HAlignment.Center;
            emptyBox.AddChild(title);

            var explain = MakeLabel(WrapText(Loc.GetString("autodoc-hud2-storage-empty-explain"), 40), TextMuted, 11);
            explain.HorizontalAlignment = HAlignment.Center;
            emptyBox.AddChild(explain);

            emptyPanel.AddChild(emptyBox);
            _storageBox.AddChild(emptyPanel);
            return;
        }

        foreach (var item in state.StorageItems)
            _storageBox.AddChild(BuildStorageCard(state, item));
    }

    private PanelContainer BuildStorageCard(AutodocBuiState state, AutodocStorageItemInfo item)
    {
        var isSelected = item.Entity != null && _selectedStorageItem == item.Entity;

        var card = new PanelContainer
        {
            PanelOverride = PanelStyle(CardBg, isSelected ? Accent : CardBorder),
            HorizontalExpand = true,
        };

        var row = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            SeparationOverride = 8,
            VerticalAlignment = VAlignment.Center,
        };
        row.Margin = new Thickness(8, 6, 8, 6);

        var sprite = new SpriteView
        {
            Stretch = SpriteView.StretchMode.Fit,
            SetSize = new Vector2(36, 36),
            MinSize = new Vector2(36, 36),
        };
        if (item.Entity is { } itemEntity)
            sprite.SetEntity(itemEntity);
        row.AddChild(sprite);

        var texts = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = 2,
            HorizontalExpand = true,
        };
        texts.AddChild(new Label
        {
            Text = item.Name,
            FontColorOverride = TextMain,
            HorizontalExpand = true,
            ClipText = true,
        });
        texts.AddChild(new Label
        {
            Text = BuildStorageItemSubText(item),
            FontColorOverride = TextMuted,
            HorizontalExpand = true,
            ClipText = true,
        });
        row.AddChild(texts);

        var buttons = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            SeparationOverride = 6,
            VerticalAlignment = VAlignment.Center,
        };

        var target = FindInstallTarget(state, item);
        var installDisabledReason = GetActionDisabledReason(state, target?.OperationId)
            ?? (target == null ? GetNoInstallTargetReason(state) : null);
        var installButton = new Button
        {
            Text = Loc.GetString("autodoc-hud2-install"),
            MinSize = new Vector2(92, 26),
            Disabled = installDisabledReason != null,
            ToolTip = installDisabledReason ?? Loc.GetString("autodoc-ui-implant-selected", ("item", item.Name)),
        };
        var installSelected = _pendingItem != null && _pendingItem == item.Entity;
        StyleButton(installButton,
            installSelected ? ButtonVariant.Selected : ButtonVariant.Normal,
            installButton.Disabled);
        if (target != null)
        {
            var capturedTarget = target;
            installButton.OnPressed += _ =>
            {
                _selectedStorageItem = item.Entity;
                _selectedStorageName = item.Name;
                if (capturedTarget.Region is { } region)
                {
                    _selectedRegion = region;
                    _tab = 0;
                }
                else if (capturedTarget.IsOtherRegion)
                {
                    _tab = 1;
                }
                SelectAndStart(capturedTarget.OperationId, item.Entity, item.Name, capturedTarget.SlotId);
            };
        }
        buttons.AddChild(installButton);

        var takeButton = new Button
        {
            Text = Loc.GetString("autodoc-hud2-take"),
            MinSize = new Vector2(76, 26),
            Disabled = state.Active,
            ToolTip = state.Active
                ? Loc.GetString("autodoc-hud2-reason-busy")
                : Loc.GetString("autodoc-hud2-take-hint", ("item", item.Name)),
        };
        StyleButton(takeButton, ButtonVariant.Normal, takeButton.Disabled);
        var entity = item.Entity;
        takeButton.OnPressed += _ => OnEjectPressed?.Invoke(entity);
        buttons.AddChild(takeButton);

        row.AddChild(buttons);
        card.AddChild(row);
        return card;
    }

    private string BuildStorageItemSubText(AutodocStorageItemInfo item)
    {
        string kindText;
        if (item.Kind == "organ")
        {
            kindText = Loc.GetString("autodoc-hud2-kind-organ");
        }
        else if (item.Kind.StartsWith("part:"))
        {
            var segments = item.Kind.Split(':');
            var typeKey = segments.Length > 1 ? $"autodoc-hud2-kind-{segments[1].ToLowerInvariant()}" : "autodoc-hud2-kind-part";
            var localized = Loc.GetString(typeKey);
            kindText = localized != typeKey ? localized : Loc.GetString("autodoc-hud2-kind-part");
            if (segments.Length > 2)
            {
                var sideKey = segments[2] switch
                {
                    "Left" => "autodoc-hud2-side-left",
                    "Right" => "autodoc-hud2-side-right",
                    _ => null,
                };
                if (sideKey != null)
                    kindText = Loc.GetString("autodoc-hud2-kind-part-side",
                        ("kind", kindText),
                        ("side", Loc.GetString(sideKey)));
            }
        }
        else
        {
            kindText = Loc.GetString("autodoc-hud2-kind-item");
        }

        return item.HealthPercent >= 0f
            ? Loc.GetString("autodoc-hud2-storage-item-health",
                ("kind", kindText),
                ("health", (int) Math.Round(item.HealthPercent)))
            : kindText;
    }

    private sealed record InstallTarget(string OperationId, string? Region, bool IsOtherRegion, string? SlotId);

    private InstallTarget? FindInstallTarget(AutodocBuiState state, AutodocStorageItemInfo item)
    {
        if (!state.HasPatient)
            return null;

        // Server computes the exact insert/attach operations this item is compatible with;
        // never guess a slot by localized organ name (two empty slots could both be organs).
        foreach (var operationId in item.CompatibleOperationIds)
        {
            if (!state.Operations.Any(o => o.Id == operationId))
                continue;

            var organ = state.Organs.FirstOrDefault(o => o.InsertOperationId == operationId);
            if (organ != null)
            {
                var organRegion = IsMainRegion(organ.Region) ? organ.Region : null;
                return new InstallTarget(operationId, organRegion, organRegion == null, null);
            }

            var part = state.BodyParts.FirstOrDefault(p => p.AttachOperationId == operationId);
            if (part != null)
            {
                var partRegion = part.PartType == "Head" ? "head" : part.PartType == "Torso" ? "torso" : null;
                return new InstallTarget(operationId, partRegion, partRegion == null, part.SlotId);
            }
        }

        return null;
    }

    private string GetNoInstallTargetReason(AutodocBuiState state)
    {
        if (!state.HasPatient)
            return Loc.GetString("autodoc-hud2-reason-no-patient");

        return Loc.GetString("autodoc-hud2-reason-no-slot");
    }

    private void BuildExtraParts(AutodocBuiState state)
    {
        if (!state.HasPatient)
            return;

        var knownParts = new HashSet<AutodocBodyPartInfo>(state.BodyParts.Where(IsDiagramPart));
        var extras = state.BodyParts.Where(p => !knownParts.Contains(p)).ToList();
        if (extras.Count == 0)
            return;

        _extraPartsBox.AddChild(MakeLabel(Loc.GetString("autodoc-hud2-extra-parts"), AccentLight, 11, mono: true));
        foreach (var part in extras)
        {
            var button = BuildPartButton(state, part);
            button.HorizontalExpand = true;
            _extraPartsBox.AddChild(button);
        }
    }

    private Button BuildPartButton(AutodocBuiState state, AutodocBodyPartInfo part)
    {
        string? operationId;
        string text;
        NetEntity? item = null;

        if (part.Present)
        {
            operationId = part.AmputateOperationId;
            text = part.Name;
        }
        else
        {
            operationId = part.AttachOperationId;
            if (operationId != null)
            {
                if (_selectedStorageItem is { } selectedPart)
                {
                    if (state.StorageItems.Any(i => i.Entity == selectedPart
                            && i.CompatibleOperationIds.Contains(operationId)))
                    {
                        item = selectedPart;
                    }
                }
                else
                {
                    item = FindMatchingStoragePart(state, part);
                }
            }
            text = Loc.GetString("autodoc-ui-part-missing", ("part", part.Name));
        }

        var disabledReason = GetActionDisabledReason(state, operationId);
        if (disabledReason == null && !part.Present && operationId != null && item == null)
            disabledReason = GetNoCompatibleReason(state, _selectedStorageItem != null);
        var selected = operationId != null && _pendingOperationId == operationId;
        var button = new Button
        {
            Text = text,
            Disabled = disabledReason != null,
            ToolTip = disabledReason ?? (part.Present
                ? Loc.GetString("autodoc-hud2-amputate-select", ("part", part.Name))
                : Loc.GetString("autodoc-ui-attach-part", ("part", part.Name))),
        };
        StyleButton(button, selected ? ButtonVariant.Selected : ButtonVariant.Normal, button.Disabled);
        if (operationId != null)
        {
            var capturedOperationId = operationId;
            var capturedItem = item;
            var capturedName = part.Name;
            var capturedSlot = part.SlotId;
            button.OnPressed += _ => SelectAndStart(capturedOperationId, capturedItem, capturedName, capturedSlot);
        }

        return button;
    }

    private static NetEntity? FindMatchingStoragePart(AutodocBuiState state, AutodocBodyPartInfo part)
    {
        if (part.AttachOperationId == null)
            return null;

        var item = state.StorageItems.FirstOrDefault(i =>
            i.Kind.StartsWith("part:") && i.CompatibleOperationIds.Contains(part.AttachOperationId));
        return item?.Entity;
    }

    private static bool IsMainRegion(string region)
    {
        return string.Equals(region, "torso", StringComparison.OrdinalIgnoreCase)
               || string.Equals(region, "head", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsDiagramPart(AutodocBodyPartInfo part)
    {
        var normalized = Normalize(part.SlotId);
        if (normalized.Contains("head") || normalized.Contains("torso"))
            return true;

        return part.PartType is "Arm" or "Hand" or "Leg" or "Foot" or "Head" or "Torso";
    }

    private static string Normalize(string slotId)
    {
        return (slotId ?? string.Empty).ToLowerInvariant().Replace("_", string.Empty).Replace(" ", string.Empty);
    }

    private static Color HealthBarColor(float healthPercent)
    {
        return healthPercent >= 60f ? OkGreen
            : healthPercent >= 30f ? WarningAmber
            : Accent;
    }

    private Label MutedLabel(string text)
    {
        return new Label
        {
            Text = WrapText(text, 72),
            FontColorOverride = TextMuted,
            HorizontalExpand = true,
        };
    }

    #endregion

    #region Pending operation selection

    private void TogglePending(string operationId, NetEntity? item, string name, string? slotId)
    {
        if (_pendingOperationId == operationId && _pendingItem == item)
        {
            ClearPending();
        }
        else
        {
            _pendingOperationId = operationId;
            _pendingItem = item;
            _pendingName = name;
            _pendingSlotId = slotId;
        }

        RefreshNow();
    }

    private void ClearPending()
    {
        _pendingOperationId = null;
        _pendingItem = null;
        _pendingName = null;
        _pendingSlotId = null;
    }

    /// <summary>
    /// Explicit action buttons ("Extract", "Implant", "Install", etc.) start their operation
    /// immediately instead of only selecting it and waiting for the separate Start button.
    /// If the operation cannot start right now it stays selected and the reason is shown.
    /// </summary>
    private void SelectAndStart(string operationId, NetEntity? item, string name, string? slotId)
    {
        _pendingOperationId = operationId;
        _pendingItem = item;
        _pendingName = name;
        _pendingSlotId = slotId;

        var state = _state;
        if (state != null && GetStartDisabledReason(state) == null)
        {
            OnStartPressed?.Invoke(operationId, item);
            ClearPending();
        }

        RefreshNow();
    }

    private void RefreshNow()
    {
        if (_state == null || Disposed)
            return;

        UpdatePersistent(_state);
        _diagram.SetPatientState(_state.BodyParts, _state.HasPatient, _selectedRegion, _pendingSlotId);
        _lastSignature = BuildSignature(_state);
        RebuildDynamic(_state);
    }

    private void OnStartButtonPressed()
    {
        var state = _state;
        if (state == null || _pendingOperationId == null || GetStartDisabledReason(state) != null)
            return;

        var operationId = _pendingOperationId;
        var item = _pendingItem;
        ClearPending();
        OnStartPressed?.Invoke(operationId, item);
        RefreshNow();
    }

    private void OnDiagramPartClicked(AutodocBodyPartInfo? part)
    {
        var state = _state;
        if (state == null || part == null)
            return;

        var normalized = Normalize(part.SlotId);
        if (normalized.Contains("head") || part.PartType == "Head")
        {
            _selectedRegion = "head";
            _tab = 0;
            RefreshNow();
            return;
        }

        if (normalized.Contains("torso") || part.PartType == "Torso")
        {
            _selectedRegion = "torso";
            _tab = 0;
            RefreshNow();
            return;
        }

        if (part.Present)
        {
            if (part.AmputateOperationId != null)
                SelectAndStart(part.AmputateOperationId, null, part.Name, part.SlotId);
            return;
        }

        if (part.AttachOperationId != null)
        {
            NetEntity? item = null;
            if (_selectedStorageItem is { } selectedPart)
            {
                if (state.StorageItems.Any(i => i.Entity == selectedPart
                        && i.CompatibleOperationIds.Contains(part.AttachOperationId)))
                {
                    item = selectedPart;
                }
            }
            else
            {
                item = FindMatchingStoragePart(state, part);
            }

            if (item == null)
                return;

            SelectAndStart(part.AttachOperationId, item, part.Name, part.SlotId);
        }
    }

    #endregion

    #region Styling helpers

    private enum ButtonVariant
    {
        Normal,
        Primary,
        Green,
        Selected,
    }

    private static void StyleButton(Button button, ButtonVariant variant, bool disabled)
    {
        Color background;
        Color border;
        Color text;

        if (disabled)
        {
            background = DisabledBg;
            border = DisabledBorder;
            text = TextMuted;
        }
        else
        {
            switch (variant)
            {
                case ButtonVariant.Primary:
                    background = Accent;
                    border = AccentLight;
                    text = Color.FromHex("#160808");
                    break;
                case ButtonVariant.Green:
                    background = new Color(88, 216, 107, 26);
                    border = OkGreenBorder;
                    text = OkGreenText;
                    break;
                case ButtonVariant.Selected:
                    background = Color.FromHex("#3A1517");
                    border = Accent;
                    text = TextMain;
                    break;
                default:
                    background = Color.FromHex("#261517");
                    border = CardBorderBright;
                    text = Color.FromHex("#FFB3B3");
                    break;
            }
        }

        button.StyleBoxOverride = new StyleBoxFlat
        {
            BackgroundColor = background,
            BorderColor = border,
            BorderThickness = new Thickness(1),
            ContentMarginLeftOverride = 8,
            ContentMarginRightOverride = 8,
            ContentMarginTopOverride = 3,
            ContentMarginBottomOverride = 3,
        };
        button.Label.FontColorOverride = text;
        ShuttleHudStyle.ApplyMono(button, 11);
    }

    private static StyleBoxFlat PanelStyle(Color background, Color borderColor)
    {
        return new StyleBoxFlat
        {
            BackgroundColor = background,
            BorderColor = borderColor,
            BorderThickness = new Thickness(1),
            ContentMarginLeftOverride = 6,
            ContentMarginRightOverride = 6,
            ContentMarginTopOverride = 4,
            ContentMarginBottomOverride = 4,
        };
    }

    private static StyleBoxFlat ChipStyle(Color borderColor, Color background)
    {
        return new StyleBoxFlat
        {
            BackgroundColor = background,
            BorderColor = borderColor,
            BorderThickness = new Thickness(1),
            ContentMarginLeftOverride = 8,
            ContentMarginRightOverride = 8,
            ContentMarginTopOverride = 3,
            ContentMarginBottomOverride = 3,
        };
    }

    private static Label MakeLabel(string text, Color color, int fontSize, bool mono = false)
    {
        var label = new Label
        {
            Text = text,
            FontColorOverride = color,
        };
        if (mono)
            ShuttleHudStyle.ApplyMono(label, fontSize);
        return label;
    }

    private static PanelContainer Spacer(bool horizontalExpand = false)
    {
        return new PanelContainer
        {
            MouseFilter = MouseFilterMode.Ignore,
            HorizontalExpand = horizontalExpand,
        };
    }

    private static void ClearChildren(BoxContainer box)
    {
        foreach (var child in box.Children.ToArray())
            box.RemoveChild(child);
    }

    #endregion
}
