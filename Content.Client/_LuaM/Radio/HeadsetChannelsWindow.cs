using Content.Client.UserInterface.Controls;
using Content.Shared._LuaM.Radio;
using Content.Shared.Radio;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Prototypes;

namespace Content.Client._LuaM.Radio;

public sealed partial class HeadsetChannelsWindow : FancyWindow
{
    [Dependency] private IPrototypeManager _proto = default!;

    public event Action<string, bool>? OnChannelToggled;

    private readonly BoxContainer _channels;
    private readonly Label _empty;

    public HeadsetChannelsWindow()
    {
        IoCManager.InjectDependencies(this);

        Title = Loc.GetString("headset-channels-window-title");
        MinWidth = 260;

        _channels = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            Margin = new Thickness(8),
        };

        _empty = new Label
        {
            Text = Loc.GetString("headset-channels-window-empty"),
            Margin = new Thickness(8),
            Visible = false,
        };

        var root = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical };
        root.AddChild(_channels);
        root.AddChild(_empty);
        ContentsContainer.AddChild(root);
    }

    public void UpdateState(HeadsetChannelsBoundUserInterfaceState state)
    {
        _channels.RemoveAllChildren();
        _empty.Visible = state.Channels.Count == 0;

        foreach (var channel in state.Channels)
        {
            var name = channel;
            var color = Color.White;
            if (_proto.TryIndex<RadioChannelPrototype>(channel, out var proto))
            {
                name = proto.LocalizedName;
                color = proto.Color;
            }

            var checkBox = new CheckBox
            {
                Text = name,
                Pressed = !state.DisabledChannels.Contains(channel),
            };
            checkBox.Label.FontColorOverride = color;

            var id = channel;
            checkBox.OnToggled += args => OnChannelToggled?.Invoke(id, args.Pressed);

            _channels.AddChild(checkBox);
        }
    }
}
