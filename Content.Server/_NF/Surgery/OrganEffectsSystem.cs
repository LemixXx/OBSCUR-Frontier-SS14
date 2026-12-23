using System.Linq;
using Content.Shared._NF.Surgery;
using Content.Shared.Body.Events;
using Robust.Shared.Serialization.Manager;

namespace Content.Server._NF.Surgery;

/// <summary>
/// Applies/removes <see cref="FunctionalOrganComponent"/> effects on bodies based on the
/// vanilla organ lifecycle events, with per-body/per-component source tracking:
///
/// - Installing an organ registers it as a source for each listed component type. The
///   component is only ADDED when the body does not already have it; if another functional
///   organ or an external source already provided it, the component is not "ours".
/// - Removing an organ unregisters that source. The component is only REMOVED when no
///   sources remain AND we were the ones who added it. Externally provided components are
///   never touched.
/// - ComponentShutdown of the organ component (admin deletion etc.) unregisters all of its
///   sources too, so effects cannot leak forever.
///
/// Idempotent: re-installing the same organ into the same body registers the source once.
/// </summary>
public sealed partial class OrganEffectsSystem : EntitySystem
{
    [Dependency] private ISerializationManager _serialization = default!;

    private sealed class SourceState
    {
        public HashSet<EntityUid> Sources = new();
        public bool AddedByUs;
    }

    private readonly Dictionary<(EntityUid Body, Type Type), SourceState> _sources = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<FunctionalOrganComponent, OrganAddedToBodyEvent>(OnOrganAddedToBody);
        SubscribeLocalEvent<FunctionalOrganComponent, OrganRemovedFromBodyEvent>(OnOrganRemovedFromBody);
        SubscribeLocalEvent<FunctionalOrganComponent, ComponentShutdown>(OnComponentShutdown);
    }

    private void OnOrganAddedToBody(Entity<FunctionalOrganComponent> ent, ref OrganAddedToBodyEvent args)
    {
        Install(ent, ent.Comp, args.Body);
    }

    private void OnOrganRemovedFromBody(Entity<FunctionalOrganComponent> ent, ref OrganRemovedFromBodyEvent args)
    {
        Uninstall(ent.Owner, ent.Comp, args.OldBody);
    }

    private void OnComponentShutdown(Entity<FunctionalOrganComponent> ent, ref ComponentShutdown args)
    {
        // The organ component is going away without (necessarily) an OrganRemovedFromBodyEvent
        // having cleaned up first (e.g. the organ entity was deleted). Drop every source
        // registration of this organ on every body it was installed into.
        List<(EntityUid Body, Type Type)>? affected = null;
        foreach (var (key, state) in _sources)
        {
            if (state.Sources.Contains(ent.Owner))
                (affected ??= new List<(EntityUid, Type)>()).Add(key);
        }

        if (affected == null)
            return;

        foreach (var key in affected)
            UnregisterSource(key.Body, key.Type, ent.Owner);
    }

    private void Install(Entity<FunctionalOrganComponent> ent, FunctionalOrganComponent comp, EntityUid body)
    {
        if (!Exists(body) || comp.Components == null)
            return;

        foreach (var entry in comp.Components.Values)
        {
            var type = entry.Component.GetType();
            var key = (body, type);

            if (!_sources.TryGetValue(key, out var state))
            {
                state = new SourceState();

                if (EntityManager.HasComponent(body, type))
                {
                    // Provided by someone else (another system/trait/external source):
                    // register as a source, but this component is not ours to remove.
                    state.AddedByUs = false;
                }
                else
                {
                    // Fresh instance per install: reusing the detached object after a prior
                    // removal would fail AddComponent's pre-add check.
                    var fresh = _serialization.CreateCopy(entry.Component, notNullableOverride: true);
                    EntityManager.AddComponent(body, fresh);
                    state.AddedByUs = true;
                }

                _sources[key] = state;
            }

            state.Sources.Add(ent.Owner);
        }
    }

    private void Uninstall(EntityUid organUid, FunctionalOrganComponent comp, EntityUid body)
    {
        if (comp.Components == null)
            return;

        foreach (var entry in comp.Components.Values)
        {
            UnregisterSource(body, entry.Component.GetType(), organUid);
        }
    }

    private void UnregisterSource(EntityUid body, Type type, EntityUid organUid)
    {
        var key = (body, type);
        if (!_sources.TryGetValue(key, out var state))
            return;

        state.Sources.Remove(organUid);
        if (state.Sources.Count > 0)
            return;

        _sources.Remove(key);

        // Only remove the component if we added it and it is still there.
        if (state.AddedByUs && Exists(body) && EntityManager.HasComponent(body, type))
        {
            var installed = EntityManager.GetComponent(body, type);
            EntityManager.RemoveComponent(body, installed);
        }
    }
}
