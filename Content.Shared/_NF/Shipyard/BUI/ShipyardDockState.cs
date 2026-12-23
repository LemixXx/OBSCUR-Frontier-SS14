using System.Numerics;
using Robust.Shared.GameObjects;
using Robust.Shared.Serialization;

namespace Content.Shared._NF.Shipyard.BUI;

[NetSerializable, Serializable]
public enum ShipyardDockStatus : byte
{
    Available,
    Occupied,
    TooLarge,
    TypeMismatch,
    Unavailable
}

[NetSerializable, Serializable]
public sealed class ShipyardDockState
{
    public NetEntity Entity;
    public string Label;
    public ShipyardDockStatus Status;

    /// <summary>
    ///     Grid the dock sits on. The client resolves it locally to draw the station map;
    ///     <see cref="Default"/> when the server did not provide map data.
    /// </summary>
    public NetEntity Grid;

    /// <summary>
    ///     Dock position in grid-local coordinates, used by the client-side station map.
    /// </summary>
    public Vector2 LocalPosition;

    /// <summary>
    ///     Wave H: dock rotation in grid-local space (radians, Angle.Theta).
    /// </summary>
    public float LocalRotationTheta;

    /// <summary>
    ///     Wave H: true for docks of grids merely docked to the station (e.g. a purchased
    ///     shuttle): shown on the map for context but not selectable as a purchase port.
    /// </summary>
    public bool IsDisplayOnly;

    /// <summary>
    ///     Wave H: the server computed a fitting docking config of the selected vessel
    ///     at this station dock; the ghost fields below describe that pose.
    /// </summary>
    public bool HasCandidateFit;

    /// <summary>
    ///     Wave H: candidate grid origin in the dock grid's local coordinates
    ///     (DockingConfig.Coordinates.Position).
    /// </summary>
    public Vector2 CandidatePosition;

    /// <summary>
    ///     Wave H: candidate grid angle relative to the dock grid (radians).
    /// </summary>
    public float CandidateAngleTheta;

    /// <summary>
    ///     Wave H: candidate grid LocalAABB center/size in candidate-local coordinates,
    ///     used as the fallback ghost rectangle when no outline was sent.
    /// </summary>
    public Vector2 CandidateAabbCenter;
    public Vector2 CandidateAabbSize;

    /// <summary>
    ///     Wave H: candidate outline edge endpoints (pairs) in candidate-local coordinates.
    /// </summary>
    public List<Vector2> CandidateOutline = new();

    /// <summary>
    ///     Wave H: candidate dock positions already transformed into the dock grid's
    ///     local coordinates.
    /// </summary>
    public List<Vector2> CandidateDockPositions = new();

    public ShipyardDockState(NetEntity entity, string label, ShipyardDockStatus status,
        NetEntity grid = default, Vector2 localPosition = default,
        float localRotationTheta = 0f, bool isDisplayOnly = false,
        bool hasCandidateFit = false, Vector2 candidatePosition = default,
        float candidateAngleTheta = 0f, Vector2 candidateAabbCenter = default,
        Vector2 candidateAabbSize = default, List<Vector2>? candidateOutline = null,
        List<Vector2>? candidateDockPositions = null)
    {
        Entity = entity;
        Label = label;
        Status = status;
        Grid = grid;
        LocalPosition = localPosition;
        LocalRotationTheta = localRotationTheta;
        IsDisplayOnly = isDisplayOnly;
        HasCandidateFit = hasCandidateFit;
        CandidatePosition = candidatePosition;
        CandidateAngleTheta = candidateAngleTheta;
        CandidateAabbCenter = candidateAabbCenter;
        CandidateAabbSize = candidateAabbSize;
        CandidateOutline = candidateOutline ?? new List<Vector2>();
        CandidateDockPositions = candidateDockPositions ?? new List<Vector2>();
    }
}
