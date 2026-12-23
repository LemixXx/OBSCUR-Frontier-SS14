using Content.Server.Administration;
using Content.Server._NF.Persistence.Systems;
using Content.Server.Database;
using Content.Shared.Administration;
using Robust.Shared.Console;

namespace Content.Server._NF.Persistence.Commands;

/// <summary>
///     Manually saves all player-owned shuttles to the persistence database.
/// </summary>
[AdminCommand(AdminFlags.Admin)]
public sealed partial class PersistShuttlesCommand : IConsoleCommand
{
    [Dependency] private IEntitySystemManager _entityManager = default!;

    public string Command => "persistshuttles";
    public string Description => "Save all player-owned shuttles to the persistence database.";
    public string Help => "persistshuttles";

    public async void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        var system = _entityManager.GetEntitySystem<ShuttlePersistenceSystem>();
        var saved = await system.SaveAllPersistedShuttlesAsync();
        shell.WriteLine($"Persisted {saved} shuttle(s).");
    }

    public CompletionResult GetCompletion(IConsoleShell shell, string[] args) => CompletionResult.Empty;
}

/// <summary>
///     Manually restores persisted player shuttles into the current round.
/// </summary>
[AdminCommand(AdminFlags.Admin)]
public sealed partial class RestoreShuttlesCommand : IConsoleCommand
{
    [Dependency] private IEntitySystemManager _entityManager = default!;

    public string Command => "restoreshuttles";
    public string Description => "Restore persisted player shuttles into the current round.";
    public string Help => "restoreshuttles";

    public async void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        var system = _entityManager.GetEntitySystem<ShuttlePersistenceSystem>();
        var restored = await system.RestorePersistedShuttlesAsync();
        shell.WriteLine($"Restored {restored} shuttle(s).");
    }

    public CompletionResult GetCompletion(IConsoleShell shell, string[] args) => CompletionResult.Empty;
}

/// <summary>
///     Lists persisted player shuttles stored in the database.
/// </summary>
[AdminCommand(AdminFlags.Admin)]
public sealed partial class ListShuttlesCommand : IConsoleCommand
{
    [Dependency] private IServerDbManager _db = default!;

    public string Command => "listshuttles";
    public string Description => "List persisted player shuttles stored in the database.";
    public string Help => "listshuttles";

    public async void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        var records = await _db.GetAllPersistedShuttlesAsync();
        if (records.Count == 0)
        {
            shell.WriteLine("No persisted shuttles.");
            return;
        }

        foreach (var record in records)
        {
            shell.WriteLine(
                $"'{record.ShuttleName}' owner='{record.OwnerName}' ownerUserId={record.OwnerUserId} vessel={record.VesselPrototypeId ?? "-"} size={record.SizeBytes} savedAt={record.SavedAt:O} offset=({record.RelativeOffsetX:F1},{record.RelativeOffsetY:F1})");
        }
    }

    public CompletionResult GetCompletion(IConsoleShell shell, string[] args) => CompletionResult.Empty;
}
