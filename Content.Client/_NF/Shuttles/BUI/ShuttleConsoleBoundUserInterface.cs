// New Frontiers - This file is licensed under AGPLv3
// Copyright (c) 2024 New Frontiers Contributors
// See AGPLv3.txt for details.
using System.Numerics;
using Content.Client.Shuttles.UI;
using Content.Shared._NF.Shuttles.Events;
using Content.Shared.Shuttles.Components;
using Content.Shared.Shuttles.Events; // OBSCUR autopilot messages

namespace Content.Client.Shuttles.BUI
{
    public sealed partial class ShuttleConsoleBoundUserInterface
    {
        private void NfOpen()
        {
            _window ??= new ShuttleConsoleWindow();
            _window.OnInertiaDampeningModeChanged += OnInertiaDampeningModeChanged;
            _window.OnServiceFlagsChanged += OnServiceFlagsChanged;
            _window.OnSetTargetCoordinates += OnSetTargetCoordinates;
            _window.OnSetHideTarget += OnSetHideTarget;
            _window.RequestTrackEntity += OnTrackEntity;
            _window.OnAutopilotSetTarget += OnAutopilotSetTarget; // OBSCUR autopilot
            _window.OnAutopilotSetEnabled += OnAutopilotSetEnabled; // OBSCUR autopilot
        }
        private void OnInertiaDampeningModeChanged(NetEntity? entityUid, InertiaDampeningMode mode)
        {
            SendMessage(new SetInertiaDampeningRequest
            {
                ShuttleEntityUid = entityUid,
                Mode = mode,
            });
        }

        private void OnServiceFlagsChanged(NetEntity? entityUid, ServiceFlags flags)
        {
            SendMessage(new SetServiceFlagsRequest
            {
                ShuttleEntityUid = entityUid,
                ServiceFlags = flags,
            });
        }

        private void OnSetTargetCoordinates(NetEntity? entityUid, Vector2 position)
        {
            SendMessage(new SetTargetCoordinatesRequest
            {
                ShuttleEntityUid = entityUid,
                TrackedPosition = position,
                TrackedEntity = NetEntity.Invalid
            });
        }

        private void OnSetHideTarget(NetEntity? entityUid, bool hide)
        {
            SendMessage(new SetHideTargetRequest
            {
                Hidden = hide
            });
        }

        private void OnAutopilotSetTarget(Vector2 target)
        {
            SendMessage(new ShuttleAutopilotSetTargetMessage
            {
                Target = target,
                TargetEntity = null
            });
        }

        private void OnAutopilotSetEnabled(bool enabled)
        {
            SendMessage(new ShuttleAutopilotSetEnabledMessage
            {
                Enabled = enabled
            });
        }

        private void OnTrackEntity(NetEntity? entityUid, NetEntity trackEntity)
        {
            SendMessage(new SetTargetCoordinatesRequest
            {
                ShuttleEntityUid = entityUid,
                TrackedPosition = Vector2.Zero, // don't care
                TrackedEntity = trackEntity
            });
        }
    }
}
