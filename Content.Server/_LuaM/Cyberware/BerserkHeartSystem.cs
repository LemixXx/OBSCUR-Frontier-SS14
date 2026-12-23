// Ported from Monolith-DS (Lua-Frontier/Monolith-DS), AGPL-3.0 - see LEGAL.md (_LuaM).
// Adaptations for Frontier: no Cyberpsychosis/Humanity (handler dropped), no
// BloodstreamSystem.WithoutBleeding helper (not present in Frontier) - self damage is
// applied directly, so it can in principle cause bleeding like any other damage.
using Content.Shared._LuaM.Cyberware;
using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using Content.Shared.Damage;
using Content.Shared.FixedPoint;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Systems;
using Content.Shared.Popups;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Timing;

namespace Content.Server._LuaM.Cyberware;

public sealed partial class BerserkHeartSystem : EntitySystem
{
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private MobThresholdSystem _thresholds = default!;
    [Dependency] private MovementSpeedModifierSystem _movement = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private IGameTiming _timing = default!;

    // Kept server-side by body so reinstalling the heart does not reset the cooldown.
    private readonly Dictionary<EntityUid, TimeSpan> _cooldowns = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<BerserkHeartComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<BerserkHeartComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<BerserkHeartComponent, ToggleBerserkHeartEvent>(OnToggle);
        // Melee damage bonus is applied by CyberwareMeleeDamageSystem (event is raised on the weapon).
        // Frontier adaptation: the donor raised its own MeleeUserHitEvent on the attacker;
        // here we listen to the vanilla MeleeHitEvent on the weapon and look at its user.
        SubscribeLocalEvent<MeleeWeaponComponent, MeleeHitEvent>(OnMeleeHit);
        SubscribeLocalEvent<BerserkHeartComponent, MobStateChangedEvent>(OnMobStateChanged);
        SubscribeLocalEvent<BerserkHeartComponent, CyberpsychosisUseImplantsEvent>(OnPsychosisUse);
    }

    // The psycho starts the heart, but never stops it.
    private void OnPsychosisUse(Entity<BerserkHeartComponent> ent, ref CyberpsychosisUseImplantsEvent args)
    {
        if (!ent.Comp.Active)
            Activate(ent);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<BerserkHeartComponent>();
        while (query.MoveNext(out var uid, out var heart))
        {
            if (!heart.Active)
            {
                UpdateCooldown(uid, heart, now);
                continue;
            }

            if (!heart.Frenzy && now >= heart.ActivatedAt + heart.FrenzyAfter)
            {
                heart.Frenzy = true;
                Dirty(uid, heart);
                _popup.PopupEntity(Loc.GetString("berserk-heart-frenzy"), uid, uid, PopupType.LargeCaution);
            }

            if (now < heart.NextDamage)
                continue;

            heart.NextDamage = now + heart.DamageInterval;

            var damage = heart.SelfDamage;
            _damageable.TryChangeDamage(uid, damage, ignoreResistances: true, interruptsDoAfters: false);
        }
    }

    // The actions system clears the action cooldown right after the toggle is handled,
    // so the heart keeps its own and puts it back on the hotbar.
    private void UpdateCooldown(EntityUid uid, BerserkHeartComponent heart, TimeSpan now)
    {
        if (!_cooldowns.TryGetValue(uid, out var end))
        {
            heart.CooldownTime = null;
            return;
        }

        if (now >= end)
        {
            _cooldowns.Remove(uid);
            heart.CooldownTime = null;
            return;
        }

        if (heart.ActionUid is { } actionUid
            && TryComp<ActionComponent>(actionUid, out var action)
            && action.Cooldown?.End != end)
        {
            var start = heart.CooldownTime?.Start ?? now;
            heart.CooldownTime = (start, end);
            _actions.SetCooldown(actionUid, start, end);
        }
    }

    private void OnStartup(Entity<BerserkHeartComponent> ent, ref ComponentStartup args)
    {
        _actions.AddAction(ent, ref ent.Comp.ActionUid, ent.Comp.ActionProto);
        var now = _timing.CurTime;
        if (_cooldowns.TryGetValue(ent.Owner, out var end) && now < end)
        {
            ent.Comp.CooldownTime = (now, end);
            _actions.SetCooldown(ent.Comp.ActionUid, now, end);
        }
        Dirty(ent);
    }

    private void OnShutdown(Entity<BerserkHeartComponent> ent, ref ComponentShutdown args)
    {
        if (TerminatingOrDeleted(ent))
        {
            _cooldowns.Remove(ent.Owner);
            return;
        }

        Deactivate(ent, playSound: false);
        _actions.RemoveAction(ent.Owner, ent.Comp.ActionUid);
    }

    private void OnToggle(Entity<BerserkHeartComponent> ent, ref ToggleBerserkHeartEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;

        if (ent.Comp.Active)
            Deactivate(ent);
        else
            Activate(ent);
    }

    private void Activate(Entity<BerserkHeartComponent> ent)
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
        comp.Frenzy = false;
        comp.ActivatedAt = _timing.CurTime;
        comp.NextDamage = _timing.CurTime + comp.DamageInterval;

        comp.OldCritThreshold = RaiseThreshold(ent, MobState.Critical, comp.CritThreshold);
        comp.OldDeadThreshold = RaiseThreshold(ent, MobState.Dead, comp.DeadThreshold);

        Dirty(ent);
        _movement.RefreshMovementSpeedModifiers(ent);

        _audio.PlayGlobal(comp.ActivateSound, ent.Owner);
        _popup.PopupEntity(Loc.GetString("berserk-heart-on"), ent, ent, PopupType.MediumCaution);
    }

    private void Deactivate(Entity<BerserkHeartComponent> ent, bool playSound = true)
    {
        if (!ent.Comp.Active)
            return;

        // Off first: putting the thresholds back can drop the user into crit, which comes back here.
        var comp = ent.Comp;
        comp.Active = false;
        comp.Frenzy = false;
        var now = _timing.CurTime;
        var end = now + comp.Cooldown;
        _cooldowns[ent.Owner] = end;
        comp.CooldownTime = (now, end);
        Dirty(ent);

        // Only restore thresholds we actually raised and that nothing else changed since.
        if (comp.OldCritThreshold is { } crit
            && _thresholds.TryGetThresholdForState(ent, MobState.Critical, out var currentCrit)
            && currentCrit == comp.CritThreshold)
            _thresholds.SetMobStateThreshold(ent, crit, MobState.Critical);

        if (comp.OldDeadThreshold is { } dead
            && _thresholds.TryGetThresholdForState(ent, MobState.Dead, out var currentDead)
            && currentDead == comp.DeadThreshold)
            _thresholds.SetMobStateThreshold(ent, dead, MobState.Dead);

        comp.OldCritThreshold = null;
        comp.OldDeadThreshold = null;

        _movement.RefreshMovementSpeedModifiers(ent);

        if (!playSound)
            return;

        _audio.PlayGlobal(comp.DeactivateSound, ent.Owner);
        _popup.PopupEntity(Loc.GetString("berserk-heart-off"), ent, ent, PopupType.Medium);
    }

    /// <summary>
    /// Raises the threshold of the state to the given value and returns the old one to restore later.
    /// Returns null if the body has no such state or already has more.
    /// </summary>
    private FixedPoint2? RaiseThreshold(EntityUid uid, MobState state, FixedPoint2 value)
    {
        if (!_thresholds.TryGetThresholdForState(uid, state, out var old) || old.Value >= value)
            return null;

        _thresholds.SetMobStateThreshold(uid, value, state);
        return old;
    }

    // Only hits on living creatures heal, so walls, crates and corpses can not be farmed.
    private void OnMeleeHit(Entity<MeleeWeaponComponent> ent, ref MeleeHitEvent args)
    {
        if (!args.IsHit)
            return;

        if (!TryComp<BerserkHeartComponent>(args.User, out var heart) || !heart.Active)
            return;

        foreach (var target in args.HitEntities)
        {
            if (target == args.User || !_mobState.IsAlive(target) && !_mobState.IsCritical(target))
                continue;

            _damageable.TryChangeDamage(args.User, heart.HealOnHit, ignoreResistances: true, interruptsDoAfters: false);
            return;
        }
    }

    // Like the sandevistan, the heart gives out when the user goes down.
    private void OnMobStateChanged(Entity<BerserkHeartComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Alive)
            Deactivate(ent);
    }
}
