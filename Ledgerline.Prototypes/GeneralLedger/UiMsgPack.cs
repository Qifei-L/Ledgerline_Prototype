using System.Buffers;
using System.Text.Json;
using MessagePack;

namespace Ledgerline.Prototypes.GeneralLedger;

/// Content negotiation for the Slint client: "Accept: application/msgpack" gets MessagePack, everything else JSON as before.
/// Decimals never become floats: they travel as strings ("1234.50"); whole numbers as integers.
public static class UiMsgPack
{
    public const string Type = "application/msgpack";

    /// Read endpoints the Slint client calls (others keep answering JSON only).
    static readonly string[] Paths =
    [
        "/api/companies", "/api/company", "/api/items", "/api/item-ledger", "/api/item-categories",
        "/api/chart", "/api/trial-balance", "/api/navigate", "/api/ui/"
    ];

    public static bool Wants(HttpContext c) =>
        c.Request.Headers.Accept.Any(a => a != null && a.Contains(Type, StringComparison.OrdinalIgnoreCase));

    /// Re-encode the endpoint's JSON answer as MessagePack when asked to (the endpoints themselves stay JSON-only).
    public static void UseUiMsgPack(this WebApplication app) => app.Use(async (c, next) =>
    {
        var path = c.Request.Path.Value ?? "";
        if (!Wants(c) || !Paths.Any(p => path.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
        {
            await next();
            return;
        }
        var original = c.Response.Body;
        using var buffer = new MemoryStream();
        c.Response.Body = buffer;
        try { await next(); }
        finally { c.Response.Body = original; }
        var json = buffer.ToArray();
        if (c.Response.ContentType?.Contains("json", StringComparison.OrdinalIgnoreCase) != true || json.Length == 0)
        {
            await original.WriteAsync(json);
            return;
        }
        var bytes = FromJson(json);
        c.Response.ContentType = Type;
        c.Response.ContentLength = bytes.Length;
        await original.WriteAsync(bytes);
    });

    static byte[] FromJson(byte[] json)
    {
        using var doc = JsonDocument.Parse(json);
        var buf = new ArrayBufferWriter<byte>(json.Length);
        var w = new MessagePackWriter(buf);
        Write(ref w, doc.RootElement);
        w.Flush();
        return buf.WrittenSpan.ToArray();
    }

    static void Write(ref MessagePackWriter w, JsonElement e)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
                w.WriteMapHeader(e.EnumerateObject().Count());
                foreach (var p in e.EnumerateObject()) { w.Write(p.Name); Write(ref w, p.Value); }
                break;
            case JsonValueKind.Array:
                w.WriteArrayHeader(e.GetArrayLength());
                foreach (var x in e.EnumerateArray()) Write(ref w, x);
                break;
            case JsonValueKind.String: w.Write(e.GetString()); break;
            case JsonValueKind.Number:
                if (e.TryGetInt64(out var i)) w.Write(i); else w.Write(e.GetRawText());
                break;
            case JsonValueKind.True: w.Write(true); break;
            case JsonValueKind.False: w.Write(false); break;
            default: w.WriteNil(); break;
        }
    }
}
