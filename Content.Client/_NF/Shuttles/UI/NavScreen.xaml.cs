// New Frontiers - This file is licensed under AGPLv3
// Copyright (c) 2024 New Frontiers Contributors
// See AGPLv3.txt for details.
using System.Numerics;
using Content.Shared._Mono.ShipGuns;
using Content.Shared._NF.Shuttles.Events;
using Content.Shared.Shuttles.BUIStates;
using Content.Shared.Shuttles.Components;
using Content.Shared.Shuttles.Events;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Maths;
using AutopilotStatusKind = Content.Shared.Shuttles.BUIStates.AutopilotStatus;

namespace Content.Client.Shuttles.UI
{
    public sealed partial class NavScreen
    {
        private readonly ButtonGroup _buttonGroup = new();
        public event Action<NetEntity?, InertiaDampeningMode>? OnInertiaDampeningModeChanged;
        public event Action<NetEntity?, ServiceFlags>? OnServiceFlagsChanged;
        public event Action<NetEntity?, Vector2>? OnSetTargetCoordinates;
        public event Action<NetEntity?, bool>? OnSetHideTarget;
        /// <summary>Console v2: transient toast shown by the shell window.</summary>
        public event Action<string>? ToastRequested;
        /// <summary>Console v2: context-bar "dock" action asks the shell to switch to Dock mode.</summary>
        public event Action? OnDockRequested;

        public event Action<Vector2>? OnAutopilotSetTarget; // OBSCUR autopilot
        public event Action<bool>? OnAutopilotSetEnabled; // OBSCUR autopilot
        public event Action<ShuttleHudCommandMessage>? OnHudCommand;

        private bool _targetCoordsModified = false;
        private Vector2? _pendingTargetCoords;
        private int _pendingTargetEchoes;
        private bool _markerModified = false;
        private Vector2? _pendingMarkerCoords;
        private int _pendingMarkerEchoes;
        private NetEntity? _pendingSelectedEntity;
        private bool _pendingSelectedCleared;
        private int _pendingSelectedEchoes;
        private bool _iffSyncing;
        private ShuttleHudState? _hudState;
        private NavInterfaceState? _navStateCache;
        private DockingInterfaceState? _dockStateCache;
        private bool _fireConnectedCache;
        private bool _stationsOnly;
        private int _filterKind; // 0 all, 1 ships, 2 stations, 3 other
        private int _filterRelation; // 0 all, 1 own, 2 enemy, 3 neutral

        private void NfInitialize()
        {
            IffSearchCriteria.OnTextChanged += args => OnIffSearchChanged(args.Text);

            MaximumIFFDistanceValue.GetChild(0).GetChild(1).Margin = new Thickness(8, 0, 0, 0);
            MaximumIFFDistanceValue.OnValueChanged += args => OnRangeFilterChanged(args);

            DampenerOff.OnPressed += _ => SetDampenerMode(InertiaDampeningMode.Off);
            DampenerOn.OnPressed += _ => SetDampenerMode(InertiaDampeningMode.Dampen);
            AnchorOn.OnPressed += _ => SetDampenerMode(InertiaDampeningMode.Anchor);

            DampenerOff.Group = _buttonGroup;
            DampenerOn.Group = _buttonGroup;
            AnchorOn.Group = _buttonGroup;

            // Send off a request to get the current dampening mode.
            _entManager.TryGetNetEntity(_shuttleEntity, out var shuttle);
            OnInertiaDampeningModeChanged?.Invoke(shuttle, InertiaDampeningMode.Query);

            ServiceFlagServices.OnPressed += _ => ToggleServiceFlags(ServiceFlags.Services);
            ServiceFlagTrade.OnPressed += _ => ToggleServiceFlags(ServiceFlags.Trade);
            ServiceFlagSocial.OnPressed += _ => ToggleServiceFlags(ServiceFlags.Social);

            TargetX.OnTextChanged += _ => _targetCoordsModified = true;
            TargetY.OnTextChanged += _ => _targetCoordsModified = true;
            TargetX.OnTextEntered += _ => SetTargetCoords();
            TargetY.OnTextEntered += _ => SetTargetCoords();
            TargetSet.OnPressed += _ => SetTargetCoords();
            TargetShow.OnPressed += _ => SetHideTarget(!TargetShow.Pressed);

            // OBSCUR autopilot: engage flies to the Target X/Y waypoint.
            AutopilotEngage.OnPressed += _ => EngageAutopilot();
            AutopilotStop.OnPressed += StopAutopilot;

            InitializeHudNav();
        }

        private void StopAutopilot(BaseButton.ButtonEventArgs _)
        {
            SendHudCommand(ShuttleHudCommand.AutopilotStop);
            OnAutopilotSetEnabled?.Invoke(false);
        }

        private void EngageAutopilot()
        {
            // With a sector object selected, engage goes through the HUD command;
            // otherwise keep the legacy waypoint flow (Target X/Y).
            if (_hudState?.SelectedTarget is { } selected)
            {
                SendHudCommand(ShuttleHudCommand.AutopilotEngage, entity: selected);
                return;
            }

            // Keep the radar marker in sync, then hand the same waypoint
            // to the server autopilot and engage it.
            if (!TryParseTargetCoords(out var target))
                return;

            SetTargetCoords(target);
            OnAutopilotSetTarget?.Invoke(target);
            OnAutopilotSetEnabled?.Invoke(true);
        }

        private void SetDampenerMode(InertiaDampeningMode mode)
        {
            NavRadar.DampeningMode = mode;
            _entManager.TryGetNetEntity(_shuttleEntity, out var shuttle);
            OnInertiaDampeningModeChanged?.Invoke(shuttle, mode);
        }

        private void SendHudCommand(
            ShuttleHudCommand command,
            NetEntity? entity = null,
            NetEntity? targetEntity = null,
            Vector2? position = null,
            Vector2? marker = null,
            bool? boolValue = null)
        {
            OnHudCommand?.Invoke(new ShuttleHudCommandMessage
            {
                Command = command,
                Entity = entity,
                TargetEntity = targetEntity,
                Position = position,
                Marker = marker,
                BoolValue = boolValue,
            });
        }

        private void InitializeHudNav()
        {
            // Radar object selection -> HUD select-target command (contract with the radar agent).
            NavRadar.OnHudObjectSelected += entity =>
            {
                SendHudCommand(ShuttleHudCommand.SelectTarget, entity: entity);
                _pendingSelectedEntity = entity;
                _pendingSelectedCleared = false;
                _pendingSelectedEchoes = 0;
                // Show the new target on the radar immediately (world position
                // from the snapshot) instead of waiting for the server echo.
                if (_hudState != null)
                {
                    foreach (var obj in _hudState.Objects)
                    {
                        if (obj.Entity == entity)
                        {
                            NavRadar.SetLocalTarget(obj.Coordinates.Position, entity);
                            break;
                        }
                    }
                }
            };

            // Wave K radar click semantics: double LMB sets the marker only,
            // RMB on the marker clears it, RMB elsewhere clears the target.
            NavRadar.OnRadarMarkerRequested += worldPosition =>
            {
                SendHudCommand(ShuttleHudCommand.SetMarker, marker: worldPosition);
                _markerModified = true;
                _pendingMarkerCoords = worldPosition;
                _pendingMarkerEchoes = 0;
                HudMarkerX.Text = FormatHudNumber(worldPosition.X);
                HudMarkerY.Text = FormatHudNumber(worldPosition.Y);
                ToastRequested?.Invoke(Loc.GetString("shuttle-console-wavek-toast-marker-set"));
            };
            NavRadar.OnRadarMarkerClearRequested += ClearHudMarker;
            NavRadar.OnRadarTargetClearRequested += () =>
            {
                // Wave K: RMB on empty radar with nothing selected is a no-op
                // (the marker is never touched here either way).
                if (_hudState?.SelectedTarget == null && _pendingSelectedEntity == null && NavRadar.Target == null)
                    return;

                ClearPendingNavTarget();
                SendHudCommand(ShuttleHudCommand.ClearTarget);
                ToastRequested?.Invoke(Loc.GetString("shuttle-console-v2-toast-target-cleared"));
            };

            // Transponder & IFF card header is the working toggle: Pressed =
            // broadcasting. The server only honours it when this shuttle has an
            // IFF console (see ShuttleConsoleSystem.Hud HudToggleIff).
            HudFiltersHeaderButton.OnToggled += args =>
            {
                if (_iffSyncing)
                    return;

                SendHudCommand(ShuttleHudCommand.ToggleIff, boolValue: args.Button.Pressed);
            };

            HudRefreshButton.OnPressed += _ =>
            {
                OnFireControlRefresh?.Invoke();
                SendHudCommand(ShuttleHudCommand.Refresh);
            };

            // Radar view buttons above the radar.
            HudRotateButton.Pressed = NavRadar.RotateWithEntity;
            HudRotateButton.OnToggled += args => NavRadar.RotateWithEntity = args.Button.Pressed;
            // HUD-FIX: under-radar anchor toggle removed; the AnchorOn dampener segment
            // (right card) is the single anchor control.
            HudResetViewButton.OnPressed += _ => NavRadar.ResetHudView();

            // Console v2 viewport chrome: layer chips mirror the inspector toggles,
            // zoom/center buttons drive the radar camera, RMB opens the context bar.
            LayerDocksButton.OnToggled += args =>
            {
                NavRadar.ShowDocks = args.Button.Pressed;
                DockToggle.Pressed = args.Button.Pressed;
            };
            LayerShipsButton.OnToggled += args =>
            {
                NavRadar.ShowIFF = args.Button.Pressed;
                // Wave K: the chip now hides HUD ships/drones (and their
                // radar hit-list entries) as well as the legacy IFF labels.
                NavRadar.ShowHudShips = args.Button.Pressed;
                IFFToggle.Pressed = args.Button.Pressed;
            };
            LayerBeaconsButton.OnToggled += args => NavRadar.ShowHudBeacons = args.Button.Pressed;
            LayerDebrisButton.OnToggled += args => NavRadar.ShowHudDebris = args.Button.Pressed;
            RadarZoomInButton.OnPressed += _ => ZoomRadar(0.8f);
            RadarZoomOutButton.OnPressed += _ => ZoomRadar(1.25f);
            RadarCenterButton.OnPressed += _ => NavRadar.ResetHudView();

            // Fix2: RadarContextBar removed — right-click is pan-only, no context buttons.

            // Collapsible right-column sections. Console v2 fix: the IFF card is a
            // static mockup card now (HudFiltersHeaderButton is a plain header, no collapse).
            BindCollapse(HudDisplayHeaderButton, HudDisplayBox, "hud-nav-display");
            // HUD-FIX: linked-ports collapse removed with the NAV ports card (see XAML).

            // Client-side radar display toggles (contract with the radar agent).
            BindDisplayToggle(HudShowNamesButton, () => NavRadar.ShowHudNames, value => NavRadar.ShowHudNames = value);
            BindDisplayToggle(HudShowDistancesButton, () => NavRadar.ShowHudDistances, value => NavRadar.ShowHudDistances = value);
            BindDisplayToggle(HudShowIconsButton, () => NavRadar.ShowHudIcons, value => NavRadar.ShowHudIcons = value);
            BindDisplayToggle(HudShowGridButton, () => NavRadar.ShowHudGrid, value => NavRadar.ShowHudGrid = value);
            BindDisplayToggle(HudShowRingsButton, () => NavRadar.ShowHudRings, value => NavRadar.ShowHudRings = value);
            BindDisplayToggle(HudShowNebulaButton, () => NavRadar.ShowHudNebula, value => NavRadar.ShowHudNebula = value);
            BindDisplayToggle(HudShowOwnButton, () => NavRadar.ShowHudOwn, value => NavRadar.ShowHudOwn = value);
            BindDisplayToggle(HudShowOthersButton, () => NavRadar.ShowHudOthers, value => NavRadar.ShowHudOthers = value);
            BindDisplayToggle(HudShowTrailsButton, () => NavRadar.ShowHudTrails, value => NavRadar.ShowHudTrails = value);

            HudBssSyncButton.OnToggled += args =>
                SendHudCommand(ShuttleHudCommand.SetBssSync, boolValue: args.Button.Pressed);

            // Target filters (client-side, applied to the HUD snapshot handed to the radar).
            HudFilterStationsButton.OnToggled += args =>
            {
                _stationsOnly = args.Button.Pressed;
                ReapplyHudFilters();
            };
            HudFilterKindButton.OnPressed += _ =>
            {
                _filterKind = (_filterKind + 1) % 4;
                UpdateFilterButtonTexts();
                ReapplyHudFilters();
            };
            HudFilterRelationButton.OnPressed += _ =>
            {
                _filterRelation = (_filterRelation + 1) % 4;
                UpdateFilterButtonTexts();
                ReapplyHudFilters();
            };
            UpdateFilterButtonTexts();
            IffSearchCriteria.OnTextChanged += _ => ReapplyHudFilters();

            // Selected-target actions.
            HudTargetFollowButton.OnPressed += _ => FollowSelectedTarget();
            // HUD-FIX: HudAutopilotFollowButton removed (duplicate follow control).
            HudAutopilotToObjectButton.OnPressed += _ =>
            {
                if (_hudState?.SelectedTarget is { } target)
                    SendHudCommand(ShuttleHudCommand.AutopilotToObject, entity: target);
            };
            // HUD-FIX: HudTargetCallButton removed (duplicate of HoloCommsButton, left card).
            HudClearTargetButton.OnPressed += _ =>
            {
                // Existing HUD ClearTarget path: the server clears RadarConsole
                // Target/TargetEntity and hides the marker (no new BUI message needed).
                ClearPendingNavTarget();
                SendHudCommand(ShuttleHudCommand.ClearTarget);
                ToastRequested?.Invoke(Loc.GetString("shuttle-console-v2-toast-target-cleared"));
            };

            // Radar marker.
            HudMarkerX.OnTextChanged += _ => _markerModified = true;
            HudMarkerY.OnTextChanged += _ => _markerModified = true;
            HudMarkerSetButton.OnPressed += _ => SetHudMarkerFromFields();
            HudMarkerShowButton.OnToggled += args =>
                SendHudCommand(ShuttleHudCommand.ToggleMarkerVisible, boolValue: args.Button.Pressed);
            HudMarkerClearButton.OnPressed += _ => ClearHudMarker();

            ApplyHudMono();
        }

        /// <summary>Wave K: clears only the HUD marker (button + RMB-on-marker share this).</summary>
        private void ClearHudMarker()
        {
            SendHudCommand(ShuttleHudCommand.ClearMarker);
            _markerModified = false;
            _pendingMarkerCoords = null;
            _pendingMarkerEchoes = 0;
            HudMarkerX.Text = "0.0";
            HudMarkerY.Text = "0.0";
            ToastRequested?.Invoke(Loc.GetString("shuttle-console-wavek-toast-marker-cleared"));
        }

        private void ClearPendingNavTarget()
        {
            _pendingSelectedEntity = null;
            _pendingSelectedCleared = true;
            _pendingSelectedEchoes = 0;
            _pendingTargetCoords = null;
            _pendingTargetEchoes = 0;
            NavRadar.ClearLocalTarget();
        }

        private void FollowSelectedTarget()
        {
            if (_hudState?.SelectedTarget is { } target)
                SendHudCommand(ShuttleHudCommand.AutopilotFollowTarget, entity: target);
        }

        private void SetHudMarkerFromFields()
        {
            var okX = float.TryParse(HudMarkerX.Text, out var px);
            var okY = float.TryParse(HudMarkerY.Text, out var py);
            SetCoordFieldValid(HudMarkerX, okX);
            SetCoordFieldValid(HudMarkerY, okY);
            if (!okX || !okY)
            {
                ToastRequested?.Invoke(Loc.GetString("shuttle-console-v2-coords-invalid"));
                return;
            }

            SendHudCommand(ShuttleHudCommand.SetMarker, marker: new Vector2(px, py));
            // Keep the typed values until the server echoes this marker, so a
            // stale in-flight snapshot cannot overwrite them (new->old->new).
            _markerModified = true;
            _pendingMarkerCoords = new Vector2(px, py);
            _pendingMarkerEchoes = 0;
        }

        private void BindDisplayToggle(Button button, Func<bool> getter, Action<bool> setter)
        {
            button.Pressed = getter();
            button.OnToggled += args => setter(args.Button.Pressed);
        }

        private void BindCollapse(Button header, Control box, string locKey)
        {
            box.Visible = header.Pressed;
            header.Text = (header.Pressed ? "▾ " : "▸ ") + Loc.GetString(locKey);
            header.OnToggled += args =>
            {
                box.Visible = args.Button.Pressed;
                header.Text = (args.Button.Pressed ? "▾ " : "▸ ") + Loc.GetString(locKey);
            };
        }

        private void UpdateFilterButtonTexts()
        {
            HudFilterKindButton.Text = Loc.GetString("hud-nav-filter-kind", ("value", Loc.GetString(_filterKind switch
            {
                1 => "hud-nav-filter-kind-ships",
                2 => "hud-nav-filter-kind-stations",
                3 => "hud-nav-filter-kind-other",
                _ => "hud-nav-filter-kind-all",
            })));
            HudFilterRelationButton.Text = Loc.GetString("hud-nav-filter-relation", ("value", Loc.GetString(_filterRelation switch
            {
                1 => "hud-nav-filter-relation-own",
                2 => "hud-nav-filter-relation-enemy",
                3 => "hud-nav-filter-relation-neutral",
                _ => "hud-nav-filter-relation-all",
            })));
        }

        private void ReapplyHudFilters()
        {
            if (_hudState != null && _navStateCache != null && _dockStateCache != null)
                UpdateHudState(_hudState, _navStateCache, _dockStateCache, _fireConnectedCache);
        }

        private void ApplyHudMono()
        {
            ShuttleHudStyle.ApplyMono(HudCommsStatus, 11);
            ShuttleHudStyle.ApplyMono(HudRefreshButton, 11);
            ShuttleHudStyle.ApplyMono(HudRotateButton, 11);
            ShuttleHudStyle.ApplyMono(HudResetViewButton, 11);
            ShuttleHudStyle.ApplyMono(HudCompassLabel, 11);
            ShuttleHudStyle.ApplyMono(NavDisplayLabel, 14);
            ShuttleHudStyle.ApplyMono(HudSpeedValue, 20);
            ShuttleHudStyle.ApplyMono(HudFilterStationsButton, 11);
            ShuttleHudStyle.ApplyMono(HudTargetName, 12);
            ShuttleHudStyle.ApplyMono(HudTargetInfo, 11);
            ShuttleHudStyle.ApplyMono(HudTargetDistance, 11);
            ShuttleHudStyle.ApplyMono(HudTargetCoords, 11);
            ShuttleHudStyle.ApplyMono(HudTargetVelocity, 11);
            ShuttleHudStyle.ApplyMono(HudTargetEmpty, 11);
            ShuttleHudStyle.ApplyMono(HudTargetFollowButton, 11);
            ShuttleHudStyle.ApplyMono(HudAutopilotToObjectButton, 11);
            ShuttleHudStyle.ApplyMono(HudAutopilotReason, 11);
            ShuttleHudStyle.ApplyMono(HudMarkerDistance, 11);
            ShuttleHudStyle.ApplyMono(HudMarkerSetButton, 12);
            ShuttleHudStyle.ApplyMono(HudMarkerShowButton, 11);
            ShuttleHudStyle.ApplyMono(HudMarkerClearButton, 11);
            ShuttleHudStyle.ApplyMono(HudDisplayHeaderButton, 11);
            ShuttleHudStyle.ApplyMono(HudFiltersHeaderButton, 11);
            ShuttleHudStyle.ApplyMono(HudFilterKindButton, 11);
            ShuttleHudStyle.ApplyMono(HudFilterRelationButton, 11);
            // Console v2 inspector badges/buttons in PT Mono.
            ShuttleHudStyle.ApplyMono(NavTargetBadge, 11);
            ShuttleHudStyle.ApplyMono(NavMoveBadge, 11);
            ShuttleHudStyle.ApplyMono(NavIffBadge, 11);
            ShuttleHudStyle.ApplyMono(NavMaxIffValue, 11);
            ShuttleHudStyle.ApplyMono(GridPosition, 12);
            ShuttleHudStyle.ApplyMono(GridOrientation, 12);
            ShuttleHudStyle.ApplyMono(GridAngularVelocity, 12);
            ShuttleHudStyle.ApplyMono(HudClearTargetButton, 11);
            ShuttleHudStyle.ApplyMono(TargetShow, 11);
            ShuttleHudStyle.ApplyMono(TargetSet, 11);
            ShuttleHudStyle.ApplyMono(DampenerOff, 11);
            ShuttleHudStyle.ApplyMono(DampenerOn, 11);
            ShuttleHudStyle.ApplyMono(AnchorOn, 11);
            ShuttleHudStyle.ApplyMono(ServiceFlagServices, 11);
            ShuttleHudStyle.ApplyMono(ServiceFlagTrade, 11);
            ShuttleHudStyle.ApplyMono(ServiceFlagSocial, 11);
            ShuttleHudStyle.ApplyMono(RadarTitleLabel, 11);
            ShuttleHudStyle.ApplyMono(LayerDocksButton, 11);
            ShuttleHudStyle.ApplyMono(LayerShipsButton, 11);
            ShuttleHudStyle.ApplyMono(LayerBeaconsButton, 11);
            ShuttleHudStyle.ApplyMono(LayerDebrisButton, 11);
            ShuttleHudStyle.ApplyMono(RadarZoomLabel, 11);
        }

        private void NfUpdateState(NavInterfaceState state)
        {
            if (NavRadar.DampeningMode == InertiaDampeningMode.Station)
            {
                DampenerModeButtons.Visible = false;
                ServiceFlagsBox.Visible = false;
            }
            else
            {
                DampenerModeButtons.Visible = true;
                ServiceFlagsBox.Visible = true;
                DampenerOff.Pressed = NavRadar.DampeningMode == InertiaDampeningMode.Off;
                DampenerOn.Pressed = NavRadar.DampeningMode == InertiaDampeningMode.Dampen;
                AnchorOn.Pressed = NavRadar.DampeningMode == InertiaDampeningMode.Anchor;
                ToggleServiceFlags(NavRadar.ServiceFlags, updateButtonsOnly: true);
            }

            // OBSCUR autopilot status/distance.
            AutopilotStatus.Text = state.AutopilotStatus switch
            {
                AutopilotStatusKind.Active => Loc.GetString("shuttle-autopilot-status-active"),
                AutopilotStatusKind.Arrived => Loc.GetString("shuttle-autopilot-status-arrived"),
                AutopilotStatusKind.Failed => Loc.GetString("shuttle-autopilot-status-failed"),
                _ => Loc.GetString("shuttle-autopilot-status-idle"),
            };
            AutopilotDistance.Text = state.AutopilotStatus == AutopilotStatusKind.Idle && state.AutopilotDistance <= 0f
                ? Loc.GetString("shuttle-autopilot-no-target")
                : Loc.GetString("shuttle-autopilot-distance", ("value", $"{state.AutopilotDistance:0}"));

            // HUD: status colour follows the autopilot state (green = flying/arrived).
            AutopilotStatus.FontColorOverride = state.AutopilotStatus switch
            {
                AutopilotStatusKind.Active => ShuttleHudStyle.Ok,
                AutopilotStatusKind.Arrived => ShuttleHudStyle.Ok,
                AutopilotStatusKind.Failed => ShuttleHudStyle.Danger,
                _ => ShuttleHudStyle.TextDim,
            };

            AutopilotDistance.FontColorOverride = state.AutopilotStatus == AutopilotStatusKind.Active
                ? ShuttleHudStyle.Text
                : ShuttleHudStyle.TextDim;

            TargetShow.Pressed = !state.HideTarget;
            if (_pendingTargetCoords is { } pendingTarget)
            {
                _pendingTargetEchoes++;
                var targetConfirmed = state.Target is { } echoedTarget
                                      && Vector2.Distance(echoedTarget, pendingTarget) < 0.5f;
                if (targetConfirmed || _pendingTargetEchoes > 10)
                {
                    _pendingTargetCoords = null;
                    _pendingTargetEchoes = 0;
                    _targetCoordsModified = false;
                }
            }

            if (!_targetCoordsModified)
            {
                if (state.Target != null)
                {
                    var target = state.Target.Value;
                    TargetX.Text = target.X.ToString("F1");
                    TargetY.Text = target.Y.ToString("F1");
                }
                else
                {
                    TargetX.Text = 0.0f.ToString("F1");
                    TargetY.Text = 0.0f.ToString("F1");
                }
            }
        }

        /// <summary>
        ///     Applies a tactical HUD snapshot: telemetry, selected target, marker,
        ///     autopilot availability, linked ports and weapon readiness decoration.
        ///     Called by the console window after the legacy NavState/gunnery updates.
        /// </summary>
        public void UpdateHudState(ShuttleHudState hud, NavInterfaceState navState, DockingInterfaceState dockState, bool fireControlConnected)
        {
            if (hud == null)
                return;

            _hudState = hud;
            _navStateCache = navState;
            _dockStateCache = dockState;
            _fireConnectedCache = fireControlConnected;

            // Console v2 viewport title/zoom readout (drawn range follows WorldRange).
            RadarTitleLabel.Text = Loc.GetString("shuttle-console-v2-radar-title",
                ("range", (int) NavRadar.WorldRange));
            RadarZoomLabel.Text = $"{Math.Clamp((int) (512f / Math.Max(1f, NavRadar.WorldRange) * 100f), 1, 999)}%";

            NavRadar.HudState = FilterHudState(hud);

            // Connection readout: fire-control link or an available holo-comms console.
            var connected = fireControlConnected || HoloCommsButton.Visible;
            HudCommsStatus.Text = Loc.GetString(connected ? "hud-nav-connected" : "hud-nav-disconnected");
            HudCommsStatus.FontColorOverride = connected ? ShuttleHudStyle.Ok : ShuttleHudStyle.Muted;

            // Telemetry from the HUD snapshot.
            var telemetry = hud.Telemetry;
            if (!string.IsNullOrWhiteSpace(telemetry.ShipName))
                NavDisplayLabel.Text = telemetry.ShipName;

            // Console v2 badges: movement designation + IFF activity.
            NavMoveBadge.Text = !string.IsNullOrWhiteSpace(telemetry.ClassId)
                ? telemetry.ClassId
                : (string.IsNullOrWhiteSpace(ShuttleDesignation.Text) ? "—" : ShuttleDesignation.Text);
            // Real transponder state from the server (IFF HideLabel flag), not
            // the local ShowIFF layer filter. No IFF console on this shuttle:
            // the header toggle is disabled and the badge says so.
            _iffSyncing = true;
            try
            {
                HudFiltersHeaderButton.Pressed = hud.HasIffConsole && hud.IffActive;
                HudFiltersHeaderButton.Disabled = !hud.HasIffConsole;
            }
            finally
            {
                _iffSyncing = false;
            }

            NavIffBadge.Text = Loc.GetString(!hud.HasIffConsole
                ? "shuttle-console-v2-iff-badge-no-console"
                : hud.IffActive
                    ? "shuttle-console-v2-iff-badge-on"
                    : "shuttle-console-v2-iff-badge-off");
            NavIffBadge.FontColorOverride = hud.HasIffConsole && hud.IffActive
                ? ShuttleHudStyle.Ok
                : ShuttleHudStyle.Muted;
            NavMaxIffValue.Text = Loc.GetString("shuttle-console-v2-iff-range",
                ("value", MaximumIFFDistanceValue.Value));
            HudSpeedValue.Text = FormatHudNumber(Math.Abs(telemetry.LinearSpeed));
            if (!string.IsNullOrWhiteSpace(telemetry.ClassId))
                ShuttleDesignation.Text = telemetry.ClassId;
            GridPosition.Text = Loc.GetString("shuttle-console-position-value",
                ("X", FormatHudNumber(telemetry.Position.X)), ("Y", FormatHudNumber(telemetry.Position.Y)));
            GridOrientation.Text = $"{telemetry.HeadingDegrees:0.0}°";
            GridLinearVelocity.Text = Loc.GetString("shuttle-console-linear-velocity-value",
                ("X", FormatHudNumber(telemetry.LinearVelocity.X)), ("Y", FormatHudNumber(telemetry.LinearVelocity.Y)));
            GridAngularVelocity.Text = Loc.GetString("shuttle-console-angular-velocity-value",
                ("angularVelocity", FormatHudNumber(-MathHelper.RadiansToDegrees(telemetry.AngularVelocity))));
            HudCompassLabel.Text = Loc.GetString("hud-nav-compass",
                ("arrow", CompassArrow(telemetry.HeadingDegrees)), ("degrees", $"{telemetry.HeadingDegrees:0}"));

            UpdateHudTarget(hud);
            // HUD-FIX: NAV linked-ports list removed; dockState is still cached for filters.

            // Autopilot availability/reason from the snapshot.
            if (hud.AutopilotActive)
            {
                AutopilotStatus.Text = Loc.GetString("shuttle-autopilot-status-active");
                AutopilotStatus.FontColorOverride = ShuttleHudStyle.Ok;
            }

            var hasReason = !string.IsNullOrWhiteSpace(hud.AutopilotReason);
            HudAutopilotReason.Visible = hasReason;
            HudAutopilotReason.Text = hasReason ? hud.AutopilotReason : string.Empty;
            AutopilotEngage.Disabled = !hud.AutopilotCanEngage;
            AutopilotEngage.ToolTip = hasReason ? hud.AutopilotReason : null;

            // Dampener segment: active mode in green.
            DampenerOff.Label.FontColorOverride = DampenerOff.Pressed ? ShuttleHudStyle.Ok : ShuttleHudStyle.TextDim;
            DampenerOn.Label.FontColorOverride = DampenerOn.Pressed ? ShuttleHudStyle.Ok : ShuttleHudStyle.TextDim;
            AnchorOn.Label.FontColorOverride = AnchorOn.Pressed ? ShuttleHudStyle.Ok : ShuttleHudStyle.TextDim;

            // Marker fields / visibility and BSS sync toggle mirror the snapshot.
            if (_pendingMarkerCoords is { } pendingMarker)
            {
                _pendingMarkerEchoes++;
                var markerConfirmed = hud.Marker is { } echoedMarker
                                      && Vector2.Distance(echoedMarker, pendingMarker) < 0.5f;
                if (markerConfirmed || _pendingMarkerEchoes > 10)
                {
                    _pendingMarkerCoords = null;
                    _pendingMarkerEchoes = 0;
                    _markerModified = false;
                }
            }

            if (hud.Marker != null && !_markerModified)
            {
                HudMarkerX.Text = FormatHudNumber(hud.Marker.Value.X);
                HudMarkerY.Text = FormatHudNumber(hud.Marker.Value.Y);
            }

            HudMarkerDistance.Text = hud.Marker != null
                ? Loc.GetString("hud-nav-target-distance", ("value", $"{hud.MarkerDistance:0}"))
                : Loc.GetString("hud-nav-marker-none");
            HudMarkerShowButton.Pressed = hud.MarkerVisible;
            HudBssSyncButton.Pressed = hud.BssSync;

        }

        private void UpdateHudTarget(ShuttleHudState hud)
        {
            ShuttleHudObject? selected = null;
            if (hud.SelectedTarget != null)
            {
                foreach (var obj in hud.Objects)
                {
                    if (obj.Entity == hud.SelectedTarget.Value)
                    {
                        selected = obj;
                        break;
                    }
                }
            }

            // Local pending selection wins over a stale snapshot (no card flicker).
            if (_pendingSelectedEntity is { } pendingEntity)
            {
                _pendingSelectedEchoes++;
                if (hud.SelectedTarget == pendingEntity)
                {
                    _pendingSelectedEntity = null;
                    _pendingSelectedEchoes = 0;
                }
                else if (_pendingSelectedEchoes <= 10)
                {
                    selected = null;
                    foreach (var obj in hud.Objects)
                    {
                        if (obj.Entity == pendingEntity)
                        {
                            selected = obj;
                            break;
                        }
                    }
                }
                else
                {
                    _pendingSelectedEntity = null;
                    _pendingSelectedEchoes = 0;
                }
            }
            else if (_pendingSelectedCleared)
            {
                _pendingSelectedEchoes++;
                if (hud.SelectedTarget == null || _pendingSelectedEchoes > 10)
                {
                    _pendingSelectedCleared = false;
                    _pendingSelectedEchoes = 0;
                }
                else
                {
                    selected = null;
                }
            }

            var hasTarget = selected != null;
            HudTargetEmpty.Visible = !hasTarget;
            HudTargetDetails.Visible = hasTarget;
            HudTargetFollowButton.Disabled = !hasTarget;
            HudAutopilotToObjectButton.Disabled = !hasTarget;
            HudClearTargetButton.Disabled = !hasTarget;
            // Console v2 target-card badge (mockup-nav).
            NavTargetBadge.Text = Loc.GetString(hasTarget
                ? "shuttle-console-v2-target-badge-on"
                : "shuttle-console-v2-target-badge-off");
            NavTargetBadge.FontColorOverride = hasTarget ? ShuttleHudStyle.Ok : ShuttleHudStyle.Muted;

            if (selected == null)
                return;

            HudTargetName.Text = $"{KindIcon(selected.Kind)} {selected.Name}";
            var infoParts = new List<string>
            {
                Loc.GetString(RelationLocKey(selected.Relation)),
                Loc.GetString(KindLocKey(selected.Kind)),
            };
            if (!string.IsNullOrWhiteSpace(selected.ClassId))
                infoParts.Add(selected.ClassId);
            if (!string.IsNullOrWhiteSpace(selected.Detail))
                infoParts.Add(selected.Detail);
            HudTargetInfo.Text = string.Join(" · ", infoParts);
            HudTargetDistance.Text = Loc.GetString("hud-nav-target-distance", ("value", $"{selected.Distance:0}"));
            HudTargetCoords.Text = Loc.GetString("hud-nav-target-coords",
                ("x", FormatHudNumber(selected.Coordinates.Position.X)),
                ("y", FormatHudNumber(selected.Coordinates.Position.Y)));
            HudTargetVelocity.Text = Loc.GetString("hud-nav-target-velocity",
                ("value", FormatHudNumber(selected.Velocity.Length())));
        }

        // HUD-FIX: UpdateHudPorts removed with the NAV linked-ports card; ports are
        // listed in the DOCK tab only. BUI dock data (navState/dockState) is unchanged.

        private ShuttleHudState FilterHudState(ShuttleHudState hud)
        {
            var search = IffSearchCriteria.Text?.Trim() ?? string.Empty;
            var maxDistance = MaximumIFFDistanceValue.Value;
            var anyFilter = _stationsOnly || _filterKind != 0 || _filterRelation != 0
                || search.Length > 0 || maxDistance < 3000;
            if (!anyFilter)
                return hud;

            var filtered = new List<ShuttleHudObject>();
            foreach (var obj in hud.Objects)
            {
                if (_stationsOnly && obj.Kind != ShuttleHudObjectKind.Station)
                    continue;
                if (_filterKind == 1 && obj.Kind != ShuttleHudObjectKind.Ship)
                    continue;
                if (_filterKind == 2 && obj.Kind != ShuttleHudObjectKind.Station)
                    continue;
                if (_filterKind == 3 && obj.Kind is ShuttleHudObjectKind.Ship or ShuttleHudObjectKind.Station)
                    continue;
                if (_filterRelation == 1 && obj.Relation is not (ShuttleHudRelation.Self or ShuttleHudRelation.Ally))
                    continue;
                if (_filterRelation == 2 && obj.Relation != ShuttleHudRelation.Hostile)
                    continue;
                if (_filterRelation == 3 && obj.Relation is not (ShuttleHudRelation.Neutral or ShuttleHudRelation.Unaffiliated))
                    continue;
                if (search.Length > 0
                    && !obj.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
                    && !obj.Detail.Contains(search, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (maxDistance < 3000 && obj.Distance > maxDistance)
                    continue;

                filtered.Add(obj);
            }

            return new ShuttleHudState
            {
                Telemetry = hud.Telemetry,
                Objects = filtered,
                SelectedTarget = hud.SelectedTarget,
                Marker = hud.Marker,
                MarkerVisible = hud.MarkerVisible,
                BssSync = hud.BssSync,
                HasAutopilotTarget = hud.HasAutopilotTarget,
                AutopilotFollowTarget = hud.AutopilotFollowTarget,
                AutopilotActive = hud.AutopilotActive,
                AutopilotCanEngage = hud.AutopilotCanEngage,
                AutopilotReason = hud.AutopilotReason,
                MarkerDistance = hud.MarkerDistance,
                HasIffConsole = hud.HasIffConsole,
                IffActive = hud.IffActive,
            };
        }

        private static string FormatHudNumber(float value)
        {
            // Russian HUD style: decimal comma ("110,9").
            return $"{value:0.0}".Replace('.', ',');
        }

        private static string CompassArrow(float headingDegrees)
        {
            var arrows = new[] { "↑", "↗", "→", "↘", "↓", "↙", "←", "↖" };
            var normalized = ((headingDegrees % 360f) + 360f) % 360f;
            var index = (int) MathF.Round(normalized / 45f) % 8;
            return arrows[index];
        }

        private static string KindIcon(ShuttleHudObjectKind kind) => kind switch
        {
            ShuttleHudObjectKind.Ship => "▶",
            ShuttleHudObjectKind.Station => "⬢",
            ShuttleHudObjectKind.Outpost => "⬢",
            ShuttleHudObjectKind.Fuel => "◉",
            ShuttleHudObjectKind.Planet => "●",
            ShuttleHudObjectKind.Drone => "✦",
            ShuttleHudObjectKind.Beacon => "◆",
            _ => "○",
        };

        private static string RelationLocKey(ShuttleHudRelation relation) => relation switch
        {
            ShuttleHudRelation.Self => "hud-nav-relation-self",
            ShuttleHudRelation.Ally => "hud-nav-relation-ally",
            ShuttleHudRelation.Neutral => "hud-nav-relation-neutral",
            ShuttleHudRelation.Hostile => "hud-nav-relation-hostile",
            ShuttleHudRelation.Unaffiliated => "hud-nav-relation-unaffiliated",
            _ => "hud-nav-relation-unknown",
        };

        private static string KindLocKey(ShuttleHudObjectKind kind) => kind switch
        {
            ShuttleHudObjectKind.Ship => "hud-nav-kind-ship",
            ShuttleHudObjectKind.Station => "hud-nav-kind-station",
            ShuttleHudObjectKind.Outpost => "hud-nav-kind-outpost",
            ShuttleHudObjectKind.Fuel => "hud-nav-kind-fuel",
            ShuttleHudObjectKind.Planet => "hud-nav-kind-planet",
            ShuttleHudObjectKind.Debris => "hud-nav-kind-debris",
            ShuttleHudObjectKind.Asteroid => "hud-nav-kind-asteroid",
            ShuttleHudObjectKind.Drone => "hud-nav-kind-drone",
            ShuttleHudObjectKind.Beacon => "hud-nav-kind-beacon",
            _ => "hud-nav-kind-other",
        };

        private void OnRangeFilterChanged(int value)
        {
            NavRadar.MaximumIFFDistance = value;
            NavMaxIffValue.Text = Loc.GetString("shuttle-console-v2-iff-range", ("value", value));
            ReapplyHudFilters();
        }

        private void ToggleServiceFlags(ServiceFlags flags, bool updateButtonsOnly = false)
        {
            if (!updateButtonsOnly)
            {
                // Special handling for ServiceFlags.None
                if (flags == ServiceFlags.None)
                {
                    // If None is being toggled, set it to None (clear all other flags)
                    // No need to check if None is already set since that check will always be false
                    NavRadar.ServiceFlags = ServiceFlags.None;
                }
                else
                {
                    // Toggle the requested flag
                    NavRadar.ServiceFlags ^= flags;

                    // If any flag other than None is set, make sure None is unset
                    if (NavRadar.ServiceFlags != 0)
                    {
                        NavRadar.ServiceFlags &= ~ServiceFlags.None; // This is redundant since None is 0
                    }
                    // If toggling resulted in no flags, set None
                    else
                    {
                        NavRadar.ServiceFlags = ServiceFlags.None;
                    }
                }
                _entManager.TryGetNetEntity(_shuttleEntity, out var shuttle);
                OnServiceFlagsChanged?.Invoke(shuttle, NavRadar.ServiceFlags);
            }

            ServiceFlagServices.Pressed = NavRadar.ServiceFlags.HasFlag(ServiceFlags.Services);
            ServiceFlagTrade.Pressed = NavRadar.ServiceFlags.HasFlag(ServiceFlags.Trade);
            ServiceFlagSocial.Pressed = NavRadar.ServiceFlags.HasFlag(ServiceFlags.Social);
        }

        private void NfAddShuttleDesignation(EntityUid? shuttle)
        {
            if (_entManager.TryGetComponent<MetaDataComponent>(shuttle, out var metadata))
            {
                var shipNameParts = metadata.EntityName.Split(' ');
                var designation = shipNameParts[^1];
                if (designation.Length > 2 && designation[2] == '-')
                {
                    NavDisplayLabel.Text = string.Join(' ', shipNameParts[..^1]);
                    ShuttleDesignation.Text = designation;
                }
                else
                    NavDisplayLabel.Text = metadata.EntityName;
            }
        }

        private bool TryParseTargetCoords(out Vector2 outputVector)
        {
            var okX = float.TryParse(TargetX.Text, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var x)
                || float.TryParse(TargetX.Text, out x);
            var okY = float.TryParse(TargetY.Text, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var y)
                || float.TryParse(TargetY.Text, out y);
            outputVector = new Vector2(okX ? x : 0f, okY ? y : 0f);
            SetCoordFieldValid(TargetX, okX);
            SetCoordFieldValid(TargetY, okY);
            return okX && okY;
        }

        private static void SetCoordFieldValid(LineEdit field, bool valid)
        {
            field.StyleBoxOverride = valid
                ? null
                : new StyleBoxFlat
                {
                    BackgroundColor = Color.FromHex("#2A1215"),
                    BorderColor = Color.FromHex("#FF6464"),
                    BorderThickness = new Thickness(1),
                };
        }

        private void SetTargetCoords()
        {
            if (!TryParseTargetCoords(out var outputVector))
            {
                ToastRequested?.Invoke(Loc.GetString("shuttle-console-v2-coords-invalid"));
                return;
            }

            SetTargetCoords(outputVector);
        }

        private void SetTargetCoords(Vector2 outputVector)
        {
            // outputVector is in WORLD (map) coordinates — the same space as
            // state.Target, the HUD marker and the sector map (see
            // ShuttleNavControl.GetLocalTargetPosition).
            NavRadar.SetLocalTarget(outputVector);
            _entManager.TryGetNetEntity(_shuttleEntity, out var shuttle);
            OnSetTargetCoordinates?.Invoke(shuttle, outputVector);
            // Keep the typed/clicked values until the server echoes this target.
            _targetCoordsModified = true;
            _pendingTargetCoords = outputVector;
            _pendingTargetEchoes = 0;
            _pendingSelectedEntity = null;
            _pendingSelectedCleared = true;
            _pendingSelectedEchoes = 0;
            ToastRequested?.Invoke(Loc.GetString("shuttle-console-v2-toast-target-set"));
        }

        /// <summary>
        /// Console v2: empty-space radar click assigns the course target (no firing).
        /// Wave K: a single click sets ONLY the target — the HUD marker is now
        /// set exclusively by a double click (OnRadarMarkerRequested above),
        /// on the radar and on the sector map alike.
        /// </summary>
        public void SetTargetFromRadarClick(Vector2 worldPosition)
        {
            SetTargetCoords(worldPosition);
        }

        public void ClearSelection()
        {
            ClearPendingNavTarget();
            SendHudCommand(ShuttleHudCommand.ClearTarget);
        }

        public void ZoomRadar(float factor)
        {
            NavRadar.WorldRange = Math.Clamp(NavRadar.WorldRange * factor, 64f, 2048f);
        }

        private void SetHideTarget(bool hide)
        {
            _entManager.TryGetNetEntity(_shuttleEntity, out var shuttle);
            OnSetHideTarget?.Invoke(shuttle, hide);
        }
    }
}
