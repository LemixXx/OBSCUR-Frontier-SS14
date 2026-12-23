using Robust.Shared.Player;

namespace Content.Server._NF.Voice;

/// <summary>
/// Local (server-only) notification that a station/global/filtered announcement is being sent.
/// Raised by the screen-announcement router alongside the chat message so the TTS system can
/// voice the same text to the same audience. <see cref="Filter"/> is null for global announcements.
/// </summary>
public sealed class TtsAnnouncementLocalEvent : EntityEventArgs
{
    public string Title { get; }
    public string Message { get; }
    public Filter? Filter { get; }

    public TtsAnnouncementLocalEvent(string title, string message, Filter? filter)
    {
        Title = title;
        Message = message;
        Filter = filter;
    }
}
