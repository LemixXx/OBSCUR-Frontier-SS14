using System.Linq;
using Content.Server.Shuttles.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Shuttles.Components;
using Content.Shared.UserInterface;

namespace Content.Server.Shuttles.Systems;

/// <summary>
///     Locks/unlocks shuttle consoles (<see cref="ShuttleConsoleLockComponent"/>).
///     A locked console refuses to open its UI and ejects any current pilot.
///     Locking is done either programmatically via <see cref="Lock"/> (e.g. by the
///     shipyard when handing over a purchased shuttle) or by swiping one's own
///     ID card / PDA (with the ID card inside) on the console, which toggles the lock.
/// </summary>
public sealed partial class ShuttleConsoleLockSystem : EntitySystem
{
    [Dependency] private SharedIdCardSystem _idCard = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedUserInterfaceSystem _ui = default!;
    [Dependency] private ShuttleConsoleSystem _shuttleConsole = default!;

    public override void Initialize()
    {
        base.Initialize();

        // OBSCUR: ActivatableUIOpenAttemptEvent for ShuttleConsoleComponent is already
        // subscribed by ShuttleConsoleSystem (only one handler per comp/event is allowed).
        SubscribeLocalEvent<ShuttleConsoleComponent, InteractUsingEvent>(OnInteractUsing);
    }

    public bool IsLocked(EntityUid console)
    {
        return TryComp<ShuttleConsoleLockComponent>(console, out var lockComp) && lockComp.Locked;
    }

    /// <summary>
    ///     Locks the console, closing its UI and removing any current pilots.
    ///     Safe to call on consoles that do not have the lock component yet.
    /// </summary>
    public bool Lock(EntityUid console)
    {
        return SetLocked(console, true);
    }

    /// <summary>
    ///     Locks every shuttle console on the given grid (used by the shipyard when
    ///     handing over a freshly purchased shuttle).
    /// </summary>
    public void LockConsolesOnGrid(EntityUid grid)
    {
        var query = EntityQueryEnumerator<ShuttleConsoleComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var xform))
        {
            if (xform.GridUid == grid)
                Lock(uid);
        }
    }

    /// <summary>Unlocks the console so its UI can be opened again.</summary>
    public bool Unlock(EntityUid console)
    {
        return SetLocked(console, false);
    }

    public bool SetLocked(EntityUid console, bool locked)
    {
        if (!TryComp<ShuttleConsoleComponent>(console, out _))
            return false;

        var lockComp = EnsureComp<ShuttleConsoleLockComponent>(console);

        if (lockComp.Locked == locked)
            return true;

        lockComp.Locked = locked;
        Dirty(console, lockComp);

        if (locked)
            EjectPilots(console);

        return true;
    }

    private void EjectPilots(EntityUid console)
    {
        _ui.CloseUi(console, ShuttleConsoleUiKey.Key);

        if (!TryComp<ShuttleConsoleComponent>(console, out var shuttleConsole))
            return;

        foreach (var pilot in shuttleConsole.SubscribedPilots.ToList())
        {
            _shuttleConsole.RemovePilot(pilot);
        }
    }

    private void OnInteractUsing(EntityUid uid, ShuttleConsoleComponent component, InteractUsingEvent args)
    {
        if (args.Handled)
            return;

        // The used item must be an ID card, or a PDA containing an ID card.
        if (!_idCard.TryGetIdCard(args.Used, out var usedCard))
            return;

        // Only the card's owner may lock/unlock: the card used must be the very
        // card the user carries (in hand, on their person or in their PDA slot).
        if (!_idCard.TryFindIdCard(args.User, out var userCard) || userCard.Owner != usedCard.Owner)
        {
            if (IsLocked(uid))
            {
                _popup.PopupEntity(Loc.GetString("shuttle-console-locked-wrong-id"), uid, args.User, PopupType.Small);
            }

            return;
        }

        args.Handled = true;

        var locked = !IsLocked(uid);
        SetLocked(uid, locked);
        _popup.PopupEntity(
            Loc.GetString(locked ? "shuttle-console-locked-on" : "shuttle-console-unlocked"),
            uid,
            args.User);
    }
}
