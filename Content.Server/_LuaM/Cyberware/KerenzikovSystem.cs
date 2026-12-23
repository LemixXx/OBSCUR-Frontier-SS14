// Compact Kerenzikov implementation adapted for Frontier - see KerenzikovComponent.cs.
// Unlike Monolith's SandevistanUser this has no time-slow and no attack-speed modifier
// (Frontier has no such mechanism); shooting stays allowed, overload damage does the work.
using Content.Shared._LuaM.Cyberware;
using Content.Shared.Actions;
using Content.Shared.Damage;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Systems;
using Content.Shared.Popups;
using Robust.Shared.Timing;

namespace Content.Server._LuaM.Cyberware;

public sealed partial class KerenzikovSystem : EntitySystem
{
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private MovementSpeedModifierSystem _movement = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private IGameTiming _timing = default!;

    // Kept server-side by body so death or reinstalling the organ does not reset the cooldown.
    private readonly Dictionary<EntityUid, TimeSpan> _cooldowns = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<KerenzikovComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<KerenzikovComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<KerenzikovComponent, ToggleKerenzikovEvent>(OnToggle);
        SubscribeLocalEvent<KerenzikovComponent, MobStateChangedEvent>(OnMobStateChanged);
        SubscribeLocalEvent<KerenzikovComponent, CyberpsychosisUseImplantsEvent>(OnPsychosisUse);
    }

    // The psycho starts the booster once it is off cooldown, but never turns it off.
    private void OnPsychosisUse(Entity<KerenzikovComponent> ent, ref CyberpsychosisUseImplantsEvent args)
    {
        if (!ent.Comp.Active)
            Activate(ent);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<KerenzikovComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (!comp.Active)
                continue;

            var elapsed = now - comp.ActivatedAt;

            if (!comp.WarnedHeavy
                && comp.HeavyOverloadAfter > TimeSpan.Zero
                && elapsed >= comp.HeavyOverloadAfter - comp.HeavyWarningBefore)
            {
                comp.WarnedHeavy = true;
                _popup.PopupEntity(Loc.GetString(comp.HeavyWarningPopup), uid, uid, PopupType.MediumCaution);
            }

            if (now < comp.NextDamage)
                continue;

            comp.NextDamage = now + comp.OverloadInterval;

            var heavy = comp.HeavyOverloadAfter > TimeSpan.Zero && elapsed >= comp.HeavyOverloadAfter;
            var damage = heavy ? comp.HeavyOverloadDamage : comp.OverloadDamage;
            _damageable.TryChangeDamage(uid, damage, ignoreResistances: true, interruptsDoAfters: false);
        }
    }

    private void OnStartup(Entity<KerenzikovComponent> ent, ref ComponentStartup args)
    {
        _actions.AddAction(ent, ref ent.Comp.ActionUid, ent.Comp.ActionProto);
        var now = _timing.CurTime;
        if (_cooldowns.TryGetValue(ent.Owner, out var end) && now < end)
            _actions.SetCooldown(ent.Comp.ActionUid, now, end);
        Dirty(ent);
    }

    private void OnShutdown(Entity<KerenzikovComponent> ent, ref ComponentShutdown args)
    {
        if (TerminatingOrDeleted(ent))
        {
            _cooldowns.Remove(ent.Owner);
            return;
        }

        Deactivate(ent);
        _actions.RemoveAction(ent.Owner, ent.Comp.ActionUid);
    }

    private void OnToggle(Entity<KerenzikovComponent> ent, ref ToggleKerenzikovEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;

        if (ent.Comp.Active)
            Deactivate(ent);
        else
            Activate(ent);
    }

    private void Activate(Entity<KerenzikovComponent> ent)
    {
        if (ent.Comp.Active || !_mobState.IsAlive(ent))
            return;

        if (_cooldowns.TryGetValue(ent.Owner, out var cooldownEnd))
        {
            if (_timing.CurTime < cooldownEnd)
                return;
            _cooldowns.Remove(ent.Owner);
        }

        var comp = ent.Comp;
        comp.Active = true;
        comp.WarnedHeavy = false;
        comp.ActivatedAt = _timing.CurTime;
        comp.NextDamage = _timing.CurTime + comp.OverloadInterval;
        // Skip the warning entirely when the heavy threshold is reached immediately/within the warning window.
        if (comp.HeavyOverloadAfter <= comp.HeavyWarningBefore)
            comp.WarnedHeavy = true;

        Dirty(ent);
        _movement.RefreshMovementSpeedModifiers(ent);
    }

    private void Deactivate(Entity<KerenzikovComponent> ent)
    {
        if (!ent.Comp.Active)
            return;

        ent.Comp.Active = false;
        Dirty(ent);

        var now = _timing.CurTime;
        var end = now + ent.Comp.Cooldown;
        _cooldowns[ent.Owner] = end;
        _actions.SetCooldown(ent.Comp.ActionUid, now, end);

        _movement.RefreshMovementSpeedModifiers(ent);
    }

    private void OnMobStateChanged(Entity<KerenzikovComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Alive)
            Deactivate(ent);
    }
}
