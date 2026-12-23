using Content.Shared.CCVar;
using Robust.Client;
using Robust.Client.Graphics;
using Robust.Shared;
using Robust.Shared.Configuration;

namespace Content.Client.GameTicking.Managers;

public sealed partial class TitleWindowManager
{
    [Dependency] private IBaseClient _client = default!;
    [Dependency] private IClyde _clyde = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IGameController _gameController = default!;

    public void Initialize()
    {
        _cfg.OnValueChanged(CVars.GameHostName, OnHostnameChange, true);
        _cfg.OnValueChanged(CCVars.GameHostnameInTitlebar, OnHostnameTitleChange, true);

        _client.RunLevelChanged += OnRunLevelChangedChange;
    }

    public void Shutdown()
    {
        _cfg.UnsubValueChanged(CVars.GameHostName, OnHostnameChange);
        _cfg.UnsubValueChanged(CCVars.GameHostnameInTitlebar, OnHostnameTitleChange);
    }

    private void OnHostnameChange(string hostname)
    {
        // OBSCUR: always show just the game title (never "MyServer - OBSCUR" or a server prefix).
        _clyde.SetWindowTitle(_gameController.GameTitle());
    }

    // Clients by default assume game.hostname_in_titlebar is true
    // but we need to clear it as soon as we join and actually receive the servers preference on this.
    // This will ensure we rerun OnHostnameChange and set the correct title bar name.
    private void OnHostnameTitleChange(bool colonthree)
    {
        OnHostnameChange(_cfg.GetCVar(CVars.GameHostName));
    }

    // This is just used we can rerun the hostname change function when we disconnect to revert back to just the games title.
    private void OnRunLevelChangedChange(object? sender, RunLevelChangedEventArgs runLevelChangedEventArgs)
    {
        OnHostnameChange(_cfg.GetCVar(CVars.GameHostName));
    }
}
