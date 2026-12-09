// A live room's danmaku as they are sent (bilibili-resolver --live-danmaku <link>): one JSON
// object per line, {"text", "color", "mode", "size"}, until the player stops this program.
//
// Bilibili sends them over a WebSocket: getDanmuInfo (WBI-signed) gives a token and servers; the
// first message signs in to the room (op 7) with the account's uid when signed in, a heartbeat
// (op 2) every 30 s keeps the connection, and the room's messages come as op 5 packets, several
// at a time compressed with Brotli (protocol 3). A dropped connection is opened again.

using System.Buffers.Binary;
using System.IO.Compression;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BilibiliResolver;

internal static partial class Program
{
    private const int OpHeartbeat = 2, OpMessage = 5, OpAuth = 7;

    private static async Task<int> LiveDanmaku(string link)
    {
        if (!Uri.TryCreate(link, UriKind.Absolute, out var uri)) return Fail("not a link: " + link);
        try
        {
            if (uri.Host.EndsWith("b23.tv", StringComparison.OrdinalIgnoreCase))
            {
                using var r = await Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead);
                uri = r.RequestMessage?.RequestUri ?? uri;
            }
            if (!uri.Host.Equals("live.bilibili.com", StringComparison.OrdinalIgnoreCase) || RoomPattern().Match(uri.AbsolutePath) is not { Success: true } m)
                return Fail("not a live room (expected live.bilibili.com/<room>)");
            await GetBuvid();
            var init = Data(await GetJson("https://api.live.bilibili.com/room/v1/Room/room_init?id=" + m.Groups[1].Value));
            var room = init["room_id"]?.GetValue<long>() ?? long.Parse(m.Groups[1].Value);

            var failures = 0;
            while (failures < 20)
            {
                var info = Data(await GetJson("https://api.live.bilibili.com/xlive/web-room/v1/index/getDanmuInfo?" + await Signed(new()
                {
                    ["id"] = room.ToString(), ["type"] = "0", ["web_location"] = "444.8",
                })));
                var token = info["token"]?.GetValue<string>() ?? "";
                var hosts = (info["host_list"]?.AsArray() ?? []).Select(h => (Host: h?["host"]?.GetValue<string>(), Port: h?["wss_port"]?.GetValue<int>() ?? 443))
                    .Where(h => h.Host is { Length: > 0 }).ToList();
                if (hosts.Count == 0) hosts.Add(("broadcastlv.chat.bilibili.com", 443));
                foreach (var (host, port) in hosts)
                {
                    var received = await Listen(new Uri($"wss://{host}:{port}/sub"), room, token);
                    // A connection that carried messages starts the count over; one that never did counts.
                    failures = received ? 0 : failures + 1;
                    await Task.Delay(TimeSpan.FromSeconds(Math.Min(30, 1 + failures)));
                }
            }
            return Fail("Bilibili's danmaku servers didn't answer");
        }
        catch (ResolveException e) { return Fail(e.Message); }
        catch (HttpRequestException e) { return Fail("Bilibili didn't answer: " + e.Message); }
        catch (TaskCanceledException) { return Fail("Bilibili didn't answer in time"); }
    }

    /// <summary>One connection, until it drops; true when it carried the room's messages.</summary>
    private static async Task<bool> Listen(Uri server, long room, string token)
    {
        using var ws = new ClientWebSocket();
        ws.Options.SetRequestHeader("User-Agent", UserAgent);
        ws.Options.SetRequestHeader("Origin", "https://live.bilibili.com");
        ws.Options.Cookies = Cookies;
        var received = false;
        using var stop = new CancellationTokenSource();
        try
        {
            using (var connect = new CancellationTokenSource(TimeSpan.FromSeconds(10)))
                await ws.ConnectAsync(server, connect.Token);
            var site = Cookies.GetCookies(new Uri("https://www.bilibili.com"));
            long.TryParse(site["DedeUserID"]?.Value, out var uid);
            var auth = new JsonObject
            {
                ["uid"] = uid, ["roomid"] = room, ["protover"] = 3, ["buvid"] = site["buvid3"]?.Value ?? "",
                ["platform"] = "web", ["type"] = 2, ["key"] = token,
            }.ToJsonString();
            await Send(ws, OpAuth, auth, stop.Token);
            _ = Heartbeat(ws, stop.Token);

            var buffer = new byte[64 * 1024];
            using var message = new MemoryStream();
            while (ws.State == WebSocketState.Open)
            {
                using var quiet = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                quiet.CancelAfter(TimeSpan.FromSeconds(70)); // no heartbeat reply in that long: gone
                var r = await ws.ReceiveAsync(buffer, quiet.Token);
                if (r.MessageType == WebSocketMessageType.Close) break;
                message.Write(buffer, 0, r.Count);
                if (!r.EndOfMessage) continue;
                if (Packets(message.GetBuffer().AsSpan(0, (int)message.Length))) received = true;
                message.SetLength(0);
            }
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException or IOException or InvalidDataException) { }
        finally { stop.Cancel(); }
        return received;
    }

    private static async Task Heartbeat(ClientWebSocket ws, CancellationToken stop)
    {
        try
        {
            while (!stop.IsCancellationRequested && ws.State == WebSocketState.Open)
            {
                await Send(ws, OpHeartbeat, "[object Object]", stop);
                await Task.Delay(TimeSpan.FromSeconds(30), stop);
            }
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException or ObjectDisposedException) { }
    }

    private static readonly SemaphoreSlim Sending = new(1, 1);

    private static async Task Send(ClientWebSocket ws, int op, string body, CancellationToken cancel)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        var packet = new byte[16 + bytes.Length];
        BinaryPrimitives.WriteUInt32BigEndian(packet, (uint)packet.Length);
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(4), 16);
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(6), 1);
        BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(8), (uint)op);
        BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(12), 1);
        bytes.CopyTo(packet, 16);
        await Sending.WaitAsync(cancel);
        try { await ws.SendAsync(packet, WebSocketMessageType.Binary, true, cancel); }
        finally { Sending.Release(); }
    }

    /// <summary>The packets in one message (compressed ones hold more packets); true when any
    /// carried the room's messages.</summary>
    private static bool Packets(ReadOnlySpan<byte> data)
    {
        var any = false;
        while (data.Length >= 16)
        {
            var length = (int)BinaryPrimitives.ReadUInt32BigEndian(data);
            var header = BinaryPrimitives.ReadUInt16BigEndian(data[4..]);
            var version = BinaryPrimitives.ReadUInt16BigEndian(data[6..]);
            var op = BinaryPrimitives.ReadUInt32BigEndian(data[8..]);
            if (length < header || length > data.Length || header < 16) break;
            var body = data[header..length];
            if (op == OpMessage)
            {
                any = true;
                if (version is 2 or 3)
                {
                    using var input = new MemoryStream(body.ToArray());
                    using System.IO.Stream unpack = version == 3 ? new BrotliStream(input, CompressionMode.Decompress) : new ZLibStream(input, CompressionMode.Decompress);
                    using var output = new MemoryStream();
                    unpack.CopyTo(output);
                    Packets(output.ToArray());
                }
                else Message(body);
            }
            data = data[length..];
        }
        return any;
    }

    /// <summary>A danmaku (cmd DANMU_MSG…): info[0] = [_, mode, size, color, …], info[1] = text.</summary>
    private static void Message(ReadOnlySpan<byte> json)
    {
        try
        {
            if (JsonNode.Parse(json.ToArray()) is not JsonObject o || o["cmd"]?.GetValue<string>() is not { } cmd
                || !cmd.StartsWith("DANMU_MSG", StringComparison.Ordinal) || o["info"] is not JsonArray info
                || info.Count < 2 || info[0] is not JsonArray meta || info[1]?.GetValue<string>() is not { Length: > 0 } text) return;
            var mode = meta.Count > 1 ? meta[1]?.GetValue<int>() ?? 1 : 1;
            var size = meta.Count > 2 ? meta[2]?.GetValue<int>() ?? 25 : 25;
            var color = meta.Count > 3 ? meta[3]?.GetValue<long>() ?? 0xFFFFFF : 0xFFFFFF;
            Console.Out.WriteLine(new JsonObject
            {
                ["text"] = text, ["color"] = color & 0xFFFFFF, ["size"] = size,
                ["mode"] = mode switch { 4 => "bottom", 5 => "top", _ => "scroll" },
            }.ToJsonString());
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { }
    }
}
