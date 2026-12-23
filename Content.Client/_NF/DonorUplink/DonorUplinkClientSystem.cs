using Content.Shared._NF.DonorUplink;
using Content.Shared.Input;
using Robust.Shared.GameObjects;
using Robust.Shared.Input.Binding;

namespace Content.Client._NF.DonorUplink;

/// <summary>
/// Client side of the donor uplink: binds <see cref="ContentKeyFunctions.OpenDonorUplink"/>
/// (F6 by default, rebindable), opens/closes <see cref="DonorUplinkWindow"/>, asks the
/// server for the catalog state and forwards claim requests. The window is updated from
/// <see cref="DonorUplinkStateEvent"/> sent (only) to this client.
/// </summary>
public sealed class DonorUplinkClientSystem : EntitySystem
{
    private DonorUplinkWindow? _window;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeNetworkEvent<DonorUplinkStateEvent>(OnStateReceived);

        CommandBinds.Builder
            .Bind(ContentKeyFunctions.OpenDonorUplink, InputCmdHandler.FromDelegate(_ => ToggleWindow(), handle: false))
            .Register<DonorUplinkClientSystem>();
    }

    public override void Shutdown()
    {
        base.Shutdown();
        CommandBinds.Unregister<DonorUplinkClientSystem>();
        _window?.Close();
        _window = null;
    }

    private void OnStateReceived(DonorUplinkStateEvent ev)
    {
        _window?.UpdateState(ev);
    }

    private void ToggleWindow()
    {
        if (_window == null)
        {
            _window = new DonorUplinkWindow();
            _window.ClaimRequested += OnClaimRequested;
        }

        if (_window.IsOpen)
        {
            _window.Close();
            return;
        }

        _window.OpenCentered();
        RaiseNetworkEvent(new DonorUplinkRequestEvent());
    }

    private void OnClaimRequested(string listingId)
    {
        RaiseNetworkEvent(new DonorUplinkClaimEvent(listingId));
    }
}
