using Content.Client.UserInterface.Fragments;
using Content.Shared._NF.Voice;
using Content.Shared.CartridgeLoader;
using Robust.Client.GameObjects;
using Robust.Client.UserInterface;

namespace Content.Client._NF.CartridgeLoader.Cartridges;

public sealed partial class VoiceRadioUi : UIFragment
{
    private VoiceRadioUiFragment? _fragment;

    public override Control GetUIFragmentRoot()
    {
        return _fragment!;
    }

    public override void Setup(BoundUserInterface userInterface, EntityUid? fragmentOwner)
    {
        _fragment = new VoiceRadioUiFragment();
        _fragment.OnAction += (action, key, name, slot) =>
        {
            var message = new CartridgeUiMessage(new VoiceRadioUiMessageEvent(action, key, name, slot));
            userInterface.SendMessage(message);
        };
    }

    public override void UpdateState(BoundUserInterfaceState state)
    {
        if (state is not VoiceRadioUiState radioState)
            return;

        _fragment?.UpdateState(radioState);
    }
}
