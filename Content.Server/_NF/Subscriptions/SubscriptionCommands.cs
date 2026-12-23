using Content.Server.Administration;
using Content.Shared._NF.CCVar;
using Content.Shared.Administration;
using Robust.Server.Player;
using Robust.Shared.Configuration;
using Robust.Shared.Console;
using Robust.Shared.Player;

namespace Content.Server._NF.Subscriptions;

/// <summary>Forces an immediate re-read of the website donations snapshot: <c>subscription_reload</c>.</summary>
[AdminCommand(AdminFlags.Admin)]
public sealed class SubscriptionReloadCommand : IConsoleCommand
{
    [Dependency] private readonly IConfigurationManager _cfg = default!;
    [Dependency] private readonly IEntitySystemManager _entities = default!;

    public string Command => "subscription_reload";
    public string Description => "Immediately re-reads the subscriptions snapshot file (subscription.sync_file).";
    public string Help => Command;

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (!_cfg.GetCVar(SubscriptionCVars.Enabled))
        {
            shell.WriteError(Loc.GetString("subscription-reload-disabled"));
            return;
        }

        var system = _entities.GetEntitySystem<SubscriptionSystem>();
        system.ReloadNow();
        shell.WriteLine(Loc.GetString("subscription-reload-done"));
    }
}

/// <summary>Shows the active subscription group and priority of a connected player: <c>subscription_get &lt;username&gt;</c>.</summary>
[AdminCommand(AdminFlags.Admin)]
public sealed class SubscriptionGetCommand : IConsoleCommand
{
    [Dependency] private readonly IPlayerManager _players = default!;
    [Dependency] private readonly IEntitySystemManager _entities = default!;

    public string Command => "subscription_get";
    public string Description => "Shows the active subscription group and priority of a connected player.";
    public string Help => $"{Command} <username>";

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length != 1)
        {
            shell.WriteError(Loc.GetString("shell-wrong-arguments-number"));
            return;
        }

        if (!_players.TryGetSessionByUsername(args[0], out var session))
        {
            shell.WriteError($"Could not find a connected player named '{args[0]}'.");
            return;
        }

        var system = _entities.GetEntitySystem<SubscriptionSystem>();
        var group = system.GetGroupId(session.UserId);
        if (group == null)
        {
            shell.WriteLine(Loc.GetString("subscription-get-none", ("name", session.Name)));
            return;
        }

        shell.WriteLine(Loc.GetString("subscription-get-info",
            ("name", session.Name), ("group", group), ("priority", system.GetPriority(session.UserId))));
    }
}
