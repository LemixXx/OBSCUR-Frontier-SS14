using Content.Shared._NF.Autodoc;
using JetBrains.Annotations;
using Robust.Client.UserInterface;

namespace Content.Client._NF.Autodoc;

[UsedImplicitly]
public sealed class AutodocBoundUserInterface : BoundUserInterface
{
    [ViewVariables]
    private AutodocWindow? _window;

    public AutodocBoundUserInterface(EntityUid owner, Enum uiKey) : base(owner, uiKey)
    {
    }

    protected override void Open()
    {
        base.Open();

        _window = this.CreateWindow<AutodocWindow>();
        _window.OnStartPressed += (operationId, itemEntity) => SendMessage(new AutodocStartMessage(operationId, itemEntity));
        _window.OnStopPressed += () => SendMessage(new AutodocStopMessage());
        _window.OnEjectPressed += itemEntity => SendMessage(new AutodocEjectItemMessage(itemEntity));
        _window.OnStoreHeldPressed += () => SendMessage(new AutodocStoreHeldMessage());
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);

        if (state is not AutodocBuiState autodocState)
            return;

        if (_window == null || _window.Disposed)
            return;

        _window.UpdateState(autodocState);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if (disposing)
            _window?.Dispose();
    }
}
