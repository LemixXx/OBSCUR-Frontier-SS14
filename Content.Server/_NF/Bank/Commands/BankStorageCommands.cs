using System.Linq;
using System.Threading.Tasks;
using Content.Server.Administration;
using Content.Server.Database;
using Content.Shared.Administration;
using Robust.Server.Player;
using Robust.Shared.Console;

namespace Content.Server._NF.Bank.Commands;

/// <summary>
///     Lists a player's persistent bank storage cells (OBSCUR bank cells).
///     Usage: bankcells &lt;username|userid&gt;
/// </summary>
[AdminCommand(AdminFlags.Admin)]
public sealed partial class BankCellsListCommand : IConsoleCommand
{
    [Dependency] private IServerDbManager _db = default!;
    [Dependency] private IPlayerManager _playerManager = default!;

    public string Command => "bankcells";
    public string Description => "List a player's bank storage cells.";
    public string Help => "bankcells <username|userid>";

    public async void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        var userId = args.Length == 1 ? await ResolveUserId(args[0]) : null;
        if (userId == null)
        {
            shell.WriteLine("Usage: bankcells <username|userid>");
            return;
        }

        var items = await _db.GetBankStorageItemsAsync(userId.Value);
        if (items.Count == 0)
        {
            shell.WriteLine($"Player {userId} has no stored bank cell items.");
            return;
        }

        foreach (var item in items)
        {
            shell.WriteLine(
                $"cell={item.CellIndex} name='{item.ItemName}' prototype={item.PrototypeId ?? "-"} size={item.SizeBytes} updatedAt={item.UpdatedAt:O}");
        }
    }

    private async Task<Guid?> ResolveUserId(string arg)
    {
        if (Guid.TryParse(arg, out var guid))
            return guid;

        var session = _playerManager.Sessions.FirstOrDefault(s => s.Name.Equals(arg, StringComparison.OrdinalIgnoreCase));
        if (session != null)
            return session.UserId.UserId;

        var record = await _db.GetPlayerRecordByUserName(arg);
        return record?.UserId.UserId;
    }

    public CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        if (args.Length == 1)
        {
            var options = _playerManager.Sessions.Select(s => s.Name).ToList();
            return CompletionResult.FromHintOptions(options, "<username|userid>");
        }

        return CompletionResult.Empty;
    }
}

/// <summary>
///     Clears one bank storage cell (or all cells) of a player. Deleted items are gone
///     for good. Usage: bankcellsclear &lt;username|userid&gt; [cell]
/// </summary>
[AdminCommand(AdminFlags.Admin)]
public sealed partial class BankCellsClearCommand : IConsoleCommand
{
    [Dependency] private IServerDbManager _db = default!;
    [Dependency] private IPlayerManager _playerManager = default!;

    public string Command => "bankcellsclear";
    public string Description => "Clear a player's bank storage cell(s). Items are permanently deleted.";
    public string Help => "bankcellsclear <username|userid> [cell]";

    public async void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        var userId = args.Length is >= 1 and <= 2 ? await ResolveUserId(args[0]) : null;
        if (userId == null)
        {
            shell.WriteLine("Usage: bankcellsclear <username|userid> [cell]");
            return;
        }

        if (args.Length == 2)
        {
            if (!int.TryParse(args[1], out var cellIndex))
            {
                shell.WriteLine("Usage: bankcellsclear <username|userid> [cell]");
                return;
            }

            var deleted = await _db.DeleteBankStorageItemAsync(userId.Value, cellIndex);
            shell.WriteLine(deleted
                ? $"Cleared bank cell {cellIndex} for {userId}."
                : $"Bank cell {cellIndex} for {userId} was already empty.");
            return;
        }

        var items = await _db.GetBankStorageItemsAsync(userId.Value);
        var cleared = 0;
        foreach (var item in items)
        {
            if (await _db.DeleteBankStorageItemAsync(userId.Value, item.CellIndex))
                cleared++;
        }

        shell.WriteLine($"Cleared {cleared} bank cell(s) for {userId}.");
    }

    private async Task<Guid?> ResolveUserId(string arg)
    {
        if (Guid.TryParse(arg, out var guid))
            return guid;

        var session = _playerManager.Sessions.FirstOrDefault(s => s.Name.Equals(arg, StringComparison.OrdinalIgnoreCase));
        if (session != null)
            return session.UserId.UserId;

        var record = await _db.GetPlayerRecordByUserName(arg);
        return record?.UserId.UserId;
    }

    public CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        if (args.Length == 1)
        {
            var options = _playerManager.Sessions.Select(s => s.Name).ToList();
            return CompletionResult.FromHintOptions(options, "<username|userid>");
        }

        return CompletionResult.Empty;
    }
}
