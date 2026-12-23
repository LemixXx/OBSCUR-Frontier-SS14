using System.Numerics;

namespace Content.Server.Shuttles.Components
{
    [RegisterComponent]
    public sealed partial class ShuttleComponent : Component
    {
        [ViewVariables]
        public bool Enabled = true;

        [ViewVariables]
        public Vector2[] CenterOfThrust = new Vector2[4];

        /// <summary>
        /// Thrust gets multiplied by this value if it's for braking.
        /// </summary>
        public const float BrakeCoefficient = 1.5f;

        /// <summary>
        /// Reference velocity the directional cap is scaled from. This is no
        /// longer a hard maximum: <see cref="GetDirectionalMaxSpeed"/> scales
        /// it by the available thrust-to-mass ratio and the grid footprint,
        /// clamped only by <see cref="AbsoluteMaxLinearVelocity"/>.
        /// </summary>
        [ViewVariables(VVAccess.ReadWrite)]
        public float BaseMaxLinearVelocity = 23.07f;  //Frontier 60 - 23.07. Upstream has it set to 60 to test and for collisions currently. Also, for some reason this value is increased by 30%, not sure if parts related or otherwise, so we do a 23.07 to reach a tier 1 velocity of 30.

        /// <summary>Hard ceiling for shuttle speed, m/s.</summary>
        public const float AbsoluteMaxLinearVelocity = 500f;

        /// <summary>Thrust acceleration (m/s^2) at which the thrust-to-mass factor is 1.</summary>
        public const float MaxVelocityReferenceAccel = 1f;

        /// <summary>Grid footprint (tiles^2, 12x12) at which the size factor is 1.</summary>
        public const float MaxVelocityReferenceArea = 144f;

        /// <summary>Lowest factor applied to the legacy directional cap.</summary>
        public const float MaxVelocityMinFactor = 0.6f;

        /// <summary>Range of the thrust-to-mass factor applied to the legacy cap.</summary>
        public const float MaxVelocityMaxThrustAccelFactor = 10f;

        /// <summary>Range of the grid-size factor applied to the legacy cap.</summary>
        public const float MaxVelocityMinSizeFactor = 0.6f;
        public const float MaxVelocityMaxSizeFactor = 1.6f;

        public const float MaxAngularVelocity = 4f;

        /// <summary>
        /// Directional speed ceiling (m/s) for a unit of travel direction.
        /// Starts from the legacy cap for that direction (which already
        /// scales with LinearThrust/BaseLinearThrust, i.e. part tiers), then:
        ///  - multiplies by sqrt(directional thrust accel / reference accel),
        ///    so more engines on a lighter grid raise the ceiling (and the
        ///    acceleration stays thrust-limited in MoverController: the cap
        ///    is never teleported to, it is only approached through thrust);
        ///  - multiplies by sqrt(reference area / grid footprint), so large
        ///    hulls are slower than small ones at equal thrust;
        ///  - never drops below <see cref="MaxVelocityMinFactor"/> of the
        ///    legacy cap and never exceeds <see cref="AbsoluteMaxLinearVelocity"/>.
        /// </summary>
        public float GetDirectionalMaxSpeed(Vector2 direction, float mass, float area)
        {
            var len = direction.Length();

            if (len <= 0f || !float.IsFinite(len))
                return 0f;

            var u = direction / len;
            var horizIndex = u.X > 0f ? 1 : 3; // east else west
            var vertIndex = u.Y > 0f ? 2 : 0; // north else south

            // Legacy directional cap: harmonic combination of the per-axis
            // thrust ratios (this is what MoverController.ObtainMaxVel used
            // to return, factored on BaseMaxLinearVelocity).
            var ratioH = BaseLinearThrust[horizIndex] > 0f
                ? LinearThrust[horizIndex] / BaseLinearThrust[horizIndex]
                : 0f;
            var ratioV = BaseLinearThrust[vertIndex] > 0f
                ? LinearThrust[vertIndex] / BaseLinearThrust[vertIndex]
                : 0f;

            var denomSq = 0f;
            if (u.X != 0f)
            {
                if (ratioH <= 0f)
                    return 0f;
                denomSq += (u.X / ratioH) * (u.X / ratioH);
            }

            if (u.Y != 0f)
            {
                if (ratioV <= 0f)
                    return 0f;
                denomSq += (u.Y / ratioV) * (u.Y / ratioV);
            }

            if (denomSq <= 0f)
                return 0f;

            var baseDir = BaseMaxLinearVelocity / MathF.Sqrt(denomSq);

            // Available acceleration along the direction, from current thrust.
            var thrustDir = MathF.Sqrt(
                (LinearThrust[horizIndex] * u.X) * (LinearThrust[horizIndex] * u.X) +
                (LinearThrust[vertIndex] * u.Y) * (LinearThrust[vertIndex] * u.Y));
            var accelDir = mass > 0f && float.IsFinite(mass) ? thrustDir / mass : 0f;

            var thrustFactor = Math.Clamp(
                MathF.Sqrt(accelDir / MaxVelocityReferenceAccel),
                MaxVelocityMinFactor,
                MaxVelocityMaxThrustAccelFactor);
            var sizeFactor = Math.Clamp(
                MathF.Sqrt(MaxVelocityReferenceArea / MathF.Max(area, 1f)),
                MaxVelocityMinSizeFactor,
                MaxVelocityMaxSizeFactor);

            var speed = baseDir * thrustFactor * sizeFactor;
            var floor = Math.Min(baseDir * MaxVelocityMinFactor, AbsoluteMaxLinearVelocity);
            return Math.Clamp(speed, floor, AbsoluteMaxLinearVelocity);
        }

        /// <summary>
        /// The cached thrust available for each cardinal direction
        /// </summary>
        [ViewVariables]
        public readonly float[] LinearThrust = new float[4];

        /// <summary>
        /// The cached thrust available for each cardinal direction, if all thrusters are T1
        /// </summary>
        [ViewVariables]
        public readonly float[] BaseLinearThrust = new float[4];

        /// <summary>
        /// The thrusters contributing to each direction for impulse.
        /// </summary>
        // No touchy
        public readonly List<EntityUid>[] LinearThrusters = new List<EntityUid>[]
        {
            new(),
            new(),
            new(),
            new(),
        };

        /// <summary>
        /// The thrusters contributing to the angular impulse of the shuttle.
        /// </summary>
        public readonly List<EntityUid> AngularThrusters = new();

        [ViewVariables]
        public float AngularThrust = 0f;

        /// <summary>
        /// A bitmask of all the directions we are considered thrusting.
        /// </summary>
        [ViewVariables]
        public DirectionFlag ThrustDirections = DirectionFlag.None;

        /// <summary>
        /// Base damping modifier applied to the shuttle's physics component when not in FTL.
        /// </summary>
        [DataField]
        public float BodyModifier = 0.25f;

        /// <summary>
        /// Final Damping Modifier for a shuttle.
        /// This value is set to 0 during FTL. And to BodyModifier when not in FTL.
        /// </summary>
        [DataField]
        public float DampingModifier;
    }
}
