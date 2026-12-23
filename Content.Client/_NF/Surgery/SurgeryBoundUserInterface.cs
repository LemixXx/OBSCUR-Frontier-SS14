using Content.Shared._NF.Surgery;
using JetBrains.Annotations;
using Robust.Client.UserInterface;
using Robust.Shared.Localization;

namespace Content.Client._NF.Surgery;

[UsedImplicitly]
public sealed class SurgeryBoundUserInterface : BoundUserInterface
{
    [ViewVariables]
    private SurgeryWindow? _window;

    public SurgeryBoundUserInterface(EntityUid owner, Enum uiKey) : base(owner, uiKey)
    {
    }

    protected override void Open()
    {
        base.Open();

        _window = this.CreateWindow<SurgeryWindow>();
        _window.Title = Loc.GetString("surgery-window-title");
        _window.OnStepPressed += OnStepPressed;
    }

    private void OnStepPressed(string operationId)
    {
        SendMessage(new SurgeryStepMessage(operationId));
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);

        if (state is not SurgeryBuiState surgeryState)
            return;

        // The window may already be closed/disposed while the server still sends state updates;
        // updating disposed controls would crash.
        if (_window == null || _window.Disposed)
            return;

        _window.UpdateState(surgeryState);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if (disposing)
        {
            _window?.Dispose();
        }
    }
}
