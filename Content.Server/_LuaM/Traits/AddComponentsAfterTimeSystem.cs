// Ported from Monolith-DS (Lua-Frontier/Monolith-DS), AGPL-3.0 - see LEGAL.md (_LuaM).
// Originally Content.Server/_Mono/PDV in Monolith-DS.
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._LuaM.Traits;

public sealed partial class AddComponentsAfterTimeSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<AddComponentsAfterTimeComponent, MapInitEvent>(OnMapInit);
    }

    private void OnMapInit(Entity<AddComponentsAfterTimeComponent> ent, ref MapInitEvent args)
    {
        ent.Comp.SelectionTime = _timing.CurTime + TimeSpan.FromMinutes(_random.NextDouble(ent.Comp.MinSelectionTime.TotalMinutes, ent.Comp.MaxSelectionTime.TotalMinutes));
        if (!_random.Prob(ent.Comp.SelectionProbability))
            RemComp<AddComponentsAfterTimeComponent>(ent);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var curTime = _timing.CurTime;
        var query = EntityQueryEnumerator<AddComponentsAfterTimeComponent>();
        while (query.MoveNext(out var ent, out var comp))
        {
            if (comp.SelectionTime > curTime)
                continue;

            EntityManager.AddComponents(ent, comp.AddComponentsOnSelection, false);

            RemComp<AddComponentsAfterTimeComponent>(ent);
        }
    }
}
