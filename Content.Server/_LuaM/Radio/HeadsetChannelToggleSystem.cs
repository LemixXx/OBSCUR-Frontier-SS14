using System.Linq;
using Content.Server.Radio.EntitySystems;
using Content.Shared._LuaM.Radio;
using Content.Shared.Interaction.Events;
using Content.Shared.Item;
using Content.Shared.Radio;
using Content.Shared.Radio.Components;
using Content.Shared.Verbs;
using Robust.Server.GameObjects;
using Robust.Shared.Utility;

namespace Content.Server._LuaM.Radio;

public sealed partial class HeadsetChannelToggleSystem : EntitySystem
{
    [Dependency] private UserInterfaceSystem _ui = default!;
    [Dependency] private HeadsetSystem _headset = default!;
    [Dependency] private IntrinsicRadioKeySystem _intrinsicKeys = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<HeadsetChannelToggleComponent, UseInHandEvent>(OnUseInHand);
        SubscribeLocalEvent<HeadsetChannelToggleComponent, GetVerbsEvent<Verb>>(OnGetVerbs);
        SubscribeLocalEvent<HeadsetChannelToggleComponent, EncryptionChannelsChangedEvent>(OnChannelsChanged);

        Subs.BuiEvents<HeadsetChannelToggleComponent>(HeadsetChannelsUiKey.Key, subs =>
        {
            subs.Event<BoundUIOpenedEvent>(OnUiOpened);
            subs.Event<HeadsetChannelToggleMessage>(OnToggleMessage);
        });
    }

    /// <summary>
    /// Whether the given channel was switched off on this headset.
    /// </summary>
    public bool IsChannelDisabled(EntityUid headset, string channel)
    {
        return TryComp<HeadsetChannelToggleComponent>(headset, out var toggle) && toggle.DisabledChannels.Contains(channel);
    }

    private void OnUseInHand(Entity<HeadsetChannelToggleComponent> ent, ref UseInHandEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = _ui.TryOpenUi(ent.Owner, HeadsetChannelsUiKey.Key, args.User);
    }

    private void OnGetVerbs(Entity<HeadsetChannelToggleComponent> ent, ref GetVerbsEvent<Verb> args)
    {
        if (!args.CanAccess || !args.CanInteract)
            return;

        // A built-in radio (e.g. an IPC) is tuned only by its owner, a headset by anyone holding it.
        if (!IsHeadsetItem(ent) && args.User != ent.Owner)
            return;

        var user = args.User;
        args.Verbs.Add(new Verb
        {
            Act = () => _ui.TryOpenUi(ent.Owner, HeadsetChannelsUiKey.Key, user),
            Icon = new SpriteSpecifier.Texture(new("/Textures/Interface/VerbIcons/settings.svg.192dpi.png")),
            Text = Loc.GetString("headset-channels-verb"),
        });
    }

    private void OnChannelsChanged(Entity<HeadsetChannelToggleComponent> ent, ref EncryptionChannelsChangedEvent args)
    {
        UpdateUi(ent);
    }

    private void OnUiOpened(Entity<HeadsetChannelToggleComponent> ent, ref BoundUIOpenedEvent args)
    {
        UpdateUi(ent);
    }

    private void OnToggleMessage(Entity<HeadsetChannelToggleComponent> ent, ref HeadsetChannelToggleMessage args)
    {
        // Mirror the verb check: a built-in radio is tuned only by its owner, a headset only by whoever holds/wears it.
        if (!args.Actor.Valid || !IsActorAllowed(ent, args.Actor))
            return;

        if (!TryComp<EncryptionKeyHolderComponent>(ent, out var keys) || !keys.Channels.Contains(args.Channel))
            return;

        var changed = args.Enabled
            ? ent.Comp.DisabledChannels.Remove(args.Channel)
            : ent.Comp.DisabledChannels.Add(args.Channel);

        if (!changed)
            return;

        Dirty(ent);
        _headset.RefreshRadioChannels(ent);
        _intrinsicKeys.Refresh(ent);
        UpdateUi(ent);
    }

    private bool IsHeadsetItem(EntityUid uid)
    {
        return HasComp<ItemComponent>(uid);
    }

    private bool IsActorAllowed(Entity<HeadsetChannelToggleComponent> ent, EntityUid actor)
    {
        if (actor == ent.Owner)
            return true;

        if (!IsHeadsetItem(ent.Owner))
            return false;

        // Headset item: only the mob currently holding/wearing it (parent is the mob) may toggle.
        return Transform(ent.Owner).ParentUid == actor;
    }

    private void UpdateUi(Entity<HeadsetChannelToggleComponent> ent)
    {
        if (!TryComp<EncryptionKeyHolderComponent>(ent, out var keys))
            return;

        var state = new HeadsetChannelsBoundUserInterfaceState(
            keys.Channels.OrderBy(c => c).ToList(),
            new HashSet<string>(ent.Comp.DisabledChannels));

        _ui.SetUiState(ent.Owner, HeadsetChannelsUiKey.Key, state);
    }
}
