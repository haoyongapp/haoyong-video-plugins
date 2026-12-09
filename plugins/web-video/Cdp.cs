using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace WebVideo;

/// <summary>A DevTools protocol connection to the browser (flattened sessions: one socket, each
/// page and frame a sessionId). Events arrive on the receive loop; send from them without waiting.</summary>
internal sealed class Cdp : IAsyncDisposable
{
    private readonly ClientWebSocket _socket = new();
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonElement>> _pending = new();
    private readonly SemaphoreSlim _sending = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    private int _nextId;
    private Task? _receiving;

    /// <summary>Where event handler failures are told (the plugin's debug output); shared with the Bilibili plugin.</summary>
    public static Action<string>? DebugLog { get; set; }

    /// <summary>method, params, sessionId (null for the browser).</summary>
    public event Action<string, JsonElement, string?>? Event;

    public async Task ConnectAsync(Uri url, CancellationToken cancel)
    {
        _socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(10);
        await _socket.ConnectAsync(url, cancel);
        _receiving = Task.Run(ReceiveLoop);
    }

    public async Task<JsonElement> Send(string method, Action<Utf8JsonWriter>? parameters = null, string? session = null, int timeoutMs = 15000)
    {
        var id = Interlocked.Increment(ref _nextId);
        var done = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = done;
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer))
        {
            w.WriteStartObject();
            w.WriteNumber("id", id);
            w.WriteString("method", method);
            if (session is not null) w.WriteString("sessionId", session);
            w.WritePropertyName("params");
            w.WriteStartObject();
            parameters?.Invoke(w);
            w.WriteEndObject();
            w.WriteEndObject();
        }
        await _sending.WaitAsync();
        try { await _socket.SendAsync(buffer.ToArray(), WebSocketMessageType.Text, true, _stop.Token); }
        finally { _sending.Release(); }
        using var timeout = new CancellationTokenSource(timeoutMs);
        await using (timeout.Token.Register(() => done.TrySetException(new TimeoutException(method))))
            return await done.Task;
    }

    /// <summary>Sends without waiting for the answer (from an event handler).</summary>
    public void Post(string method, Action<Utf8JsonWriter>? parameters = null, string? session = null) =>
        _ = Send(method, parameters, session).ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);

    private async Task ReceiveLoop()
    {
        var chunk = new byte[64 * 1024];
        using var message = new MemoryStream();
        try
        {
            while (_socket.State == WebSocketState.Open && !_stop.IsCancellationRequested)
            {
                var r = await _socket.ReceiveAsync(chunk, _stop.Token);
                if (r.MessageType == WebSocketMessageType.Close) break;
                message.Write(chunk, 0, r.Count);
                if (!r.EndOfMessage) continue;
                JsonElement root;
                try { root = JsonDocument.Parse(message.ToArray()).RootElement.Clone(); }
                catch (JsonException) { message.SetLength(0); continue; }
                message.SetLength(0);
                if (root.TryGetProperty("id", out var idElement) && idElement.TryGetInt32(out var id))
                {
                    if (!_pending.TryRemove(id, out var done)) continue;
                    if (root.TryGetProperty("error", out var error)) done.TrySetException(new CdpException(error.ToString()));
                    else done.TrySetResult(root.TryGetProperty("result", out var result) ? result : default);
                }
                else if (root.TryGetProperty("method", out var method))
                {
                    var p = root.TryGetProperty("params", out var ps) ? ps : default;
                    var s = root.TryGetProperty("sessionId", out var sid) ? sid.GetString() : null;
                    try { Event?.Invoke(method.GetString()!, p, s); }
                    catch (Exception e) { DebugLog?.Invoke("event " + method.GetString() + ": " + e.Message); }
                }
            }
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException) { }
        foreach (var p in _pending.Values) p.TrySetException(new CdpException("disconnected"));
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        try { if (_socket.State == WebSocketState.Open) await _socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None); }
        catch (Exception e) when (e is WebSocketException or ObjectDisposedException) { }
        if (_receiving is not null) await Task.WhenAny(_receiving, Task.Delay(1000));
        _socket.Dispose();
    }
}

internal sealed class CdpException(string message) : Exception(message);

internal static class Json
{
    public static string? Str(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    public static JsonElement Obj(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Object ? v : default;

    public static double? Num(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    public static string Text(Action<Utf8JsonWriter> write)
    {
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer, new JsonWriterOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
            write(w);
        return Encoding.UTF8.GetString(buffer.ToArray());
    }
}
