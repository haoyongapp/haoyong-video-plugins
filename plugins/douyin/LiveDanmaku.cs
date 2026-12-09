// A live room's danmaku as they are sent (douyin --live-danmaku <live room link>): one JSON
// object per line, {"text": …}, until the player stops this program.
//
// Douyin sends a room's chat over a WebSocket whose address the page signs. The plugin doesn't
// connect itself: the headless Edge keeps the room's page open (its video blocked) and the plugin
// reads the messages that page receives. Each is a protobuf PushFrame whose payload (gzip) is a
// Response holding Messages; a WebcastChatMessage's third field is the comment's text.
using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using WebVideo;

namespace Douyin;

internal static class LiveDanmaku
{
    /// <summary>With no message this long, the page is loaded again (its connection may be dead).</summary>
    private static readonly TimeSpan Quiet = TimeSpan.FromSeconds(90);

    public static async Task<int> RunAsync(string link)
    {
        if (!Uri.TryCreate(link, UriKind.Absolute, out var uri) || !Links.IsDouyinHost(uri.Host) || Links.RoomId(uri) is not { } room)
            throw new Failure("This isn't a link to a Douyin video or live room.");
        if (Browsers.Find() is null) throw new Failure("Microsoft Edge wasn't found. It is needed to look into web pages (it comes with Windows).");

        return await Pages.WithEdgeAsync<int>(async edge =>
        {
            var lastMessage = Stopwatch.StartNew();
            var closed = false;
            var output = Console.Out;
            var gate = new object();
            edge.OnSocketMessage += bytes =>
            {
                List<string> comments;
                try { comments = Comments(bytes); }
                catch (Exception e) when (e is InvalidDataException or IndexOutOfRangeException or ArgumentException or OverflowException)
                {
                    Program.Debug("unreadable message: " + e.Message);
                    return;
                }
                lock (gate)
                {
                    lastMessage.Restart();
                    foreach (var text in comments)
                        output.WriteLine(new JsonObject { ["text"] = text }.ToJsonString(Program.JsonOptions));
                    if (comments.Count > 0) output.Flush();
                }
            };
            edge.OnSocketClosed += () => { lock (gate) closed = true; };

            await edge.NavigateAsync(Links.Room(room));
            while (true)
            {
                await Task.Delay(1000);
                bool again;
                lock (gate) { again = closed || lastMessage.Elapsed > Quiet; }
                if (!again) continue;
                Program.Debug(closed ? "chat connection closed: loading the room again" : "no chat for a while: loading the room again");
                await Task.Delay(3000);
                lock (gate) { closed = false; lastMessage.Restart(); }
                await edge.NavigateAsync(Links.Room(room));
            }
        });
    }

    /// <summary>The comments (chat texts) in one message of the room's WebSocket.</summary>
    public static List<string> Comments(byte[] frame)
    {
        var list = new List<string>();
        byte[]? payload = null;
        var gzip = false;
        foreach (var (field, value) in Fields(frame))
        {
            if (field == 8) payload = value.ToArray();
            else if (field == 5 && Header(value) is ("compress_type", "gzip")) gzip = true;
        }
        if (payload is null || payload.Length == 0) return list;
        if (gzip || payload is [0x1f, 0x8b, ..]) payload = Gunzip(payload);

        foreach (var (field, message) in Fields(payload))
        {
            if (field != 1) continue; // Response.messages
            string? method = null;
            ReadOnlyMemory<byte> body = default;
            foreach (var (f, v) in Fields(message))
            {
                if (f == 1) method = Encoding.UTF8.GetString(v.Span);
                else if (f == 2) body = v;
            }
            if (method != "WebcastChatMessage") continue;
            foreach (var (f, v) in Fields(body))
                if (f == 3 && Encoding.UTF8.GetString(v.Span).Trim() is { Length: > 0 } text) list.Add(text);
        }
        return list;
    }

    private static (string, string)? Header(ReadOnlyMemory<byte> entry)
    {
        string key = "", value = "";
        foreach (var (f, v) in Fields(entry))
        {
            if (f == 1) key = Encoding.UTF8.GetString(v.Span);
            else if (f == 2) value = Encoding.UTF8.GetString(v.Span);
        }
        return (key, value);
    }

    private static byte[] Gunzip(byte[] data)
    {
        using var input = new GZipStream(new MemoryStream(data), CompressionMode.Decompress);
        using var result = new MemoryStream();
        input.CopyTo(result);
        return result.ToArray();
    }

    /// <summary>The length-delimited fields (wire type 2) of a protobuf message; others are skipped.</summary>
    private static List<(int Field, ReadOnlyMemory<byte> Value)> Fields(ReadOnlyMemory<byte> message)
    {
        var fields = new List<(int, ReadOnlyMemory<byte>)>();
        var span = message.Span;
        var at = 0;
        while (at < span.Length)
        {
            var key = Varint(span, ref at);
            var field = (int)(key >> 3);
            switch (key & 7)
            {
                case 0: Varint(span, ref at); break;
                case 1: at += 8; break;
                case 5: at += 4; break;
                case 2:
                {
                    var length = checked((int)Varint(span, ref at));
                    if (length < 0 || at + length > span.Length) throw new InvalidDataException("field runs past the message");
                    fields.Add((field, message.Slice(at, length)));
                    at += length;
                    break;
                }
                default: throw new InvalidDataException("unknown wire type " + (key & 7));
            }
        }
        return fields;
    }

    private static ulong Varint(ReadOnlySpan<byte> span, ref int at)
    {
        ulong value = 0;
        for (var shift = 0; shift < 64; shift += 7)
        {
            var b = span[at++];
            value |= (ulong)(b & 0x7f) << shift;
            if (b < 0x80) return value;
        }
        throw new InvalidDataException("varint too long");
    }
}
