// Frontier adaptation: Goobstation Multishot (dual wield) is not ported, so the
// multishot granting/penalty-skip parts are dropped; classification, examine lines
// and the forbidden-gun block remain.
using Content.Shared._LuaM.Weapons;
using Content.Shared.Popups;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Shared._LuaM.Cowboy;

public sealed partial class CowboySystem : EntitySystem
{
    [Dependency] private IPrototypeManager _prototype = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private SharedPopupSystem _popup = default!;

    private enum GunClass : byte
    {
        Other,
        Pistol,
        SawnOff,
        Forbidden,
    }

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<CowboyComponent, ShotAttemptedEvent>(OnShotAttempted);
        SubscribeLocalEvent<CowboyComponent, GunExaminedByEvent>(OnGunExamined);
        SubscribeLocalEvent<PrototypesReloadedEventArgs>(OnPrototypesReloaded);
    }

    private void OnPrototypesReloaded(PrototypesReloadedEventArgs args)
    {
        if (!args.WasModified<EntityPrototype>())
            return;

        var query = EntityQueryEnumerator<CowboyComponent>();
        while (query.MoveNext(out var cowboy))
        {
            cowboy.GunClassCache.Clear();
        }
    }

    private void OnGunExamined(Entity<CowboyComponent> ent, ref GunExaminedByEvent args)
    {
        var text = Classify(args.Gun, ent.Comp) switch
        {
            GunClass.Forbidden => "cowboy-examine-forbidden",
            GunClass.Pistol => "cowboy-examine-pistol",
            GunClass.SawnOff => "cowboy-examine-sawn-off",
            _ => null,
        };

        if (text != null)
            args.Examine.PushMarkup(Loc.GetString(text), -1);
    }

    private void OnShotAttempted(Entity<CowboyComponent> ent, ref ShotAttemptedEvent args)
    {
        if (Classify(args.Used, ent.Comp) != GunClass.Forbidden)
            return;

        args.Cancel();

        if (_timing.CurTime < ent.Comp.NextPopup)
            return;

        ent.Comp.NextPopup = _timing.CurTime + ent.Comp.PopupCooldown;
        _popup.PopupClient(Loc.GetString("cowboy-cannot-fire"), ent, ent);
    }

    private GunClass Classify(EntityUid gun, CowboyComponent cowboy)
    {
        if (MetaData(gun).EntityPrototype is not { } proto)
            return GunClass.Other;

        if (cowboy.GunClassCache.TryGetValue(proto.ID, out var cached))
            return (GunClass) cached;

        var result = ClassifyPrototype(proto.ID, cowboy);
        cowboy.GunClassCache[proto.ID] = (byte) result;
        return result;
    }

    private GunClass ClassifyPrototype(string protoId, CowboyComponent cowboy)
    {
        var pistol = false;
        var forbidden = false;
        foreach (var (id, _) in _prototype.EnumerateAllParents<EntityPrototype>(protoId, true))
        {
            // sawn-offs inherit from shotguns, so they win over the forbidden list
            if (cowboy.SawnOffBases.Contains(id))
                return GunClass.SawnOff;

            pistol |= cowboy.PistolBases.Contains(id);
            forbidden |= cowboy.ForbiddenBases.Contains(id);
        }

        if (pistol)
            return GunClass.Pistol;

        return forbidden ? GunClass.Forbidden : GunClass.Other;
    }
}
