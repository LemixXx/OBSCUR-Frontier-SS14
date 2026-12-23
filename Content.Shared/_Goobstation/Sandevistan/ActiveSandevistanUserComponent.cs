// Ported from Monolith-DS (Lua-Frontier/Monolith-DS), AGPL-3.0 - see LEGAL.md (_Goobstation).
// Frontier adaptation: moved to Shared so the prototype component registry (FunctionalOrgan)
// deserializes on the client too; the logic stays server-side in SandevistanSystem.
namespace Content.Shared._Goobstation.Sandevistan;

/// <summary>
/// Marker component for currently enabled Sandevistan users, optimizing query.
/// </summary>
[RegisterComponent]
public sealed partial class ActiveSandevistanUserComponent : Component;
