using Content.Server.Administration;
using Content.Shared._NF.DonorUplink;
using Content.Shared.Administration;
using Robust.Server.Player;
using Robust.Shared.Console;
using Robust.Shared.Player;

namespace Content.Server._NF.DonorUplink;

/// <summary>
/// Overrides the donor tier of a connected player for donor uplink testing without a real
/// auth session: <c>donor_uplink_set_tier &lt;username&gt; &lt;None|Revolutionary|SyndicateAgent|NuclearOperative&gt;</c>.
/// </summary>
[AdminCommand(AdminFlags.Admin)]
public sealed class DonorUplinkSetTierCommand : IConsoleCommand
{
    [Dependency] private readonly IPlayerManager _players = default!;
    [Dependency] private readonly IEntitySystemManager _entities = default!;

    public string Command => "donor_uplink_set_tier";
    public string Description => "Sets a player's donor uplink tier override (None clears it back to the auth PatronTier).";
    public string Help => $"{Command} <username> <None|Revolutionary|SyndicateAgent|NuclearOperative>";

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length != 2)
        {
            shell.WriteError(Loc.GetString("shell-wrong-arguments-number"));
            return;
        }

        if (!_players.TryGetSessionByUsername(args[0], out var session))
        {
            shell.WriteError($"Could not find a connected player named '{args[0]}'.");
            return;
        }

        if (!DonorTierExtensions.TryParseTier(args[1], out var tier))
        {
            shell.WriteError($"Unknown donor tier '{args[1]}'. Use None, Revolutionary, SyndicateAgent or NuclearOperative.");
            return;
        }

        var system = _entities.GetEntitySystem<DonorUplinkSystem>();
        system.SetTierOverride(session.UserId, tier);
        system.SendStateTo(session);
        shell.WriteLine($"Set donor uplink tier of {session.Name} to {tier}.");
    }
}
