// New Frontiers - This file is licensed under AGPLv3
// Copyright (c) 2024 New Frontiers Contributors
// See AGPLv3.txt for details.
using System.Numerics;
using Content.Client._WG.Planets;
using Content.Shared._NF.Shuttles.Events;
using Content.Shared.Shuttles.Components;

namespace Content.Client.Shuttles.UI
{
    public sealed partial class ShuttleConsoleWindow
    {
        public event Action<NetEntity?, InertiaDampeningMode>? OnInertiaDampeningModeChanged;
        public event Action<NetEntity?, ServiceFlags>? OnServiceFlagsChanged;
        public event Action<NetEntity?, Vector2>? OnSetTargetCoordinates;
        public event Action<NetEntity?, bool>? OnSetHideTarget;
        public event Action<Vector2>? OnAutopilotSetTarget; // OBSCUR autopilot
        public event Action<bool>? OnAutopilotSetEnabled; // OBSCUR autopilot

        /// <summary>Planet flight bar under the viewport (WGOrbitButton host); bound in UpdateState.</summary>
        private WGPlanetOrbitBar? _orbitBar;

        private void NfInitialize()
        {
            // OBSCUR: planet orbit/atmosphere/liftoff buttons as their own full-width row at the
            // bottom of the window, directly above the hint bar. (Fix2: previously appended to
            // Contents, where the three VerticalExpand screens could squeeze it to zero height;
            // the root row is measured independently of the viewport screens.)
            _orbitBar = new WGPlanetOrbitBar();
            var footerRow = ShuttleFooterHint.Parent;
            if (footerRow?.Parent is { } rootVertical)
            {
                rootVertical.RemoveChild(footerRow);
                rootVertical.AddChild(_orbitBar);
                rootVertical.AddChild(footerRow);
            }
            else
            {
                Contents.AddChild(_orbitBar); // fallback: viewport column
            }
            NavContainer.OnInertiaDampeningModeChanged += (entity, mode) =>
            {
                OnInertiaDampeningModeChanged?.Invoke(entity, mode);
            };
            NavContainer.OnServiceFlagsChanged += (entity, flags) =>
            {
                OnServiceFlagsChanged?.Invoke(entity, flags);
            };
            NavContainer.OnSetTargetCoordinates += (entity, position) =>
            {
                OnSetTargetCoordinates?.Invoke(entity, position);
            };
            NavContainer.OnSetHideTarget += (entity, hide) =>
            {
                OnSetHideTarget?.Invoke(entity, hide);
            };
            NavContainer.OnAutopilotSetTarget += target =>
            {
                OnAutopilotSetTarget?.Invoke(target);
            };
            NavContainer.OnAutopilotSetEnabled += enabled =>
            {
                OnAutopilotSetEnabled?.Invoke(enabled);
            };
        }

    }
}
