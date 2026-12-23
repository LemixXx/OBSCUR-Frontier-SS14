using Content.Shared.Construction;
using Content.Shared.Construction.Steps;

// Ported from Monolith-DS (AGPL-3.0): lets systems (e.g. turret IFF) adjust construction
// tool-use durations. The donor's ConstructionToolUseStartedEvent is not ported (unused here).
namespace Content.Server.Construction;

[ByRefEvent]
public record struct GetConstructionToolUseDurationEvent(
    EntityUid User,
    EntityUid Tool,
    // OBSCUR adaptation: nullable because this fork's HandleInteraction has no edge parameter.
    ConstructionGraphEdge? Edge,
    ToolConstructionGraphStep Step,
    TimeSpan Duration);
