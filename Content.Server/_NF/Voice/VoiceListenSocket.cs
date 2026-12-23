using System;
using System.Collections.Generic;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Robust.Shared.Log;

namespace Content.Server._NF.Voice;

/// <summary>
/// Server-side listen socket to the voice proxy (/ws?token=...&amp;role=listen) for one player voice
/// session. The official engine sandbox blocks WebSocket APIs in Content.Client, so the game server
/// receives the proximity/radio audio frames destined for this player and relays them to the
/// owner client through <c>VoiceAudioEvent</c>. Room metadata is relayed from the regular HTTP poll.
/// Thread-safe: the receive loop enqueues frames, the main thread drains them.
/// </summary>
internal sealed class VoiceListenSocket : IDisposable
{
    private const int ReconnectDelayMs = 2000;
    private const int ConnectTimeoutMs = 5000;
    private const int MaxMessageBytes = 64 * 1024;
    private const int MaxQueuedFrames = 200;

    private readonly ISawmill _log;
    private readonly string _sessionId;
    private readonly CancellationTokenSource _cts = new();
    private readonly object _gate = new();
    private readonly Queue<byte[]> _frames = new();

    private string _url;
    private ClientWebSocket? _socket;
    private bool _disposed;

    public VoiceListenSocket(ISawmill log, string sessionId, string url)
    {
        _log = log;
        _sessionId = sessionId;
        _url = url;
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
        }

        _ = Task.Run(() => RunAsync(_cts.Token));
    }

    /// <summary>Updates the URL used by future reconnect attempts (the token may be reissued).</summary>
    public void UpdateUrl(string url)
    {
        lock (_gate)
            _url = url;
    }

    public bool TryDequeueFrame(out byte[] frame)
    {
        lock (_gate)
        {
            if (_frames.Count > 0)
            {
                frame = _frames.Dequeue();
                return true;
            }
        }

        frame = Array.Empty<byte>();
        return false;
    }

    public void Dispose()
    {
        ClientWebSocket? socket;
        lock (_gate)
        {
            if (_disposed)
                return;

            _disposed = true;
            _frames.Clear();
            socket = _socket;
            _socket = null;
        }

        try
        {
            _cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The loop already finished.
        }

        if (socket != null)
        {
            try
            {
                socket.Abort();
            }
            catch (Exception)
            {
                // Best effort: the receive loop cleans up.
            }
        }
    }

    private void EnqueueFrame(byte[] frame)
    {
        lock (_gate)
        {
            if (_disposed)
                return;

            if (_frames.Count >= MaxQueuedFrames)
                _frames.Dequeue();
            _frames.Enqueue(frame);
        }
    }

    private async Task RunAsync(CancellationToken ct)
    {
        var failing = false;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                string url;
                lock (_gate)
                {
                    if (_disposed)
                        return;
                    url = _url;
                }

                if (string.IsNullOrEmpty(url))
                {
                    await Task.Delay(ReconnectDelayMs, ct).ConfigureAwait(false);
                    continue;
                }

                var ws = new ClientWebSocket();
                ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);

                lock (_gate)
                {
                    if (_disposed || ct.IsCancellationRequested)
                    {
                        ws.Dispose();
                        return;
                    }

                    _socket = ws;
                }

                try
                {
                    using (var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                    {
                        connectCts.CancelAfter(ConnectTimeoutMs);
                        await ws.ConnectAsync(new Uri(url), connectCts.Token).ConfigureAwait(false);
                    }

                    if (failing)
                    {
                        failing = false;
                        _log.Debug($"Voice listen relay connected: {_sessionId}");
                    }
                    else
                    {
                        _log.Debug($"Voice listen relay connected: {_sessionId}");
                    }

                    await ReceiveLoopAsync(ws, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // Cancelled (dispose) or connect timeout.
                }
                catch (ObjectDisposedException)
                {
                    // Socket was aborted while disposing.
                }
                catch (WebSocketException e)
                {
                    if (!ct.IsCancellationRequested && !failing)
                    {
                        failing = true;
                        _log.Debug($"Voice listen relay for {_sessionId} unavailable ({e.Message}); retrying");
                    }
                }
                catch (Exception e)
                {
                    if (!ct.IsCancellationRequested && !failing)
                    {
                        failing = true;
                        _log.Debug($"Voice listen relay for {_sessionId} failed ({e.Message}); retrying");
                    }
                }
                finally
                {
                    lock (_gate)
                    {
                        if (ReferenceEquals(_socket, ws))
                            _socket = null;
                    }

                    try
                    {
                        ws.Abort();
                    }
                    catch (Exception)
                    {
                        // Ignore.
                    }

                    try
                    {
                        ws.Dispose();
                    }
                    catch (Exception)
                    {
                        // Ignore.
                    }
                }

                if (ct.IsCancellationRequested)
                    break;

                try
                {
                    await Task.Delay(ReconnectDelayMs, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
        finally
        {
            try
            {
                _cts.Dispose();
            }
            catch (ObjectDisposedException)
            {
                // Already disposed.
            }
        }
    }

    private async Task ReceiveLoopAsync(ClientWebSocket ws, CancellationToken ct)
    {
        var buffer = new byte[8192];
        using var message = new MemoryStream();

        while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            message.SetLength(0);
            WebSocketReceiveResult result;
            do
            {
                result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct).ConfigureAwait(false);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    var code = ws.CloseStatus.HasValue ? (int) ws.CloseStatus.Value : 0;
                    _log.Debug($"Voice listen relay closed: session={_sessionId} code={code} reason={ws.CloseStatusDescription}");
                    return;
                }

                if (result.Count > 0)
                    message.Write(buffer, 0, result.Count);

                if (message.Length > MaxMessageBytes)
                    return;
            }
            while (!result.EndOfMessage);

            if (result.MessageType == WebSocketMessageType.Binary)
            {
                if (message.Length <= 0 || message.Length > ushort.MaxValue)
                    continue;

                EnqueueFrame(message.ToArray());
            }
            else if (result.MessageType == WebSocketMessageType.Text)
            {
                // welcome/presence/error are not needed here: the room state comes from the
                // HTTP session poll, which also stays authoritative for the speaking indicator.
                if (message.Length > 0 && message.Length <= 512)
                {
                    var text = Encoding.UTF8.GetString(message.GetBuffer(), 0, (int) message.Length);
                    if (text.Contains("\"type\":\"error\"", StringComparison.Ordinal))
                        _log.Debug($"Voice listen relay error for {_sessionId}: {text}");
                }
            }
        }
    }
}
