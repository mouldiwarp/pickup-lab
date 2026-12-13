// C# counterpart of Sources/PickupLabCore/DeviceClient.swift (plus the DeviceSource protocols from Store.swift).
using System.Globalization;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace PickupLab.Core;

public enum DeviceErrorKind { NotAllowed, NoHost, Timeout, Http, BadResponse, Connection, Empty }

/// Swift's `DeviceError`. `Message` is the same text as its `errorDescription`.
public sealed class DeviceException : Exception
{
    public DeviceErrorKind Kind { get; }
    /// The path or label (NotAllowed, Timeout, Http, BadResponse, Empty) or the connection message (Connection).
    public string Detail { get; }
    /// HTTP status (Http only).
    public int Status { get; }

    DeviceException(DeviceErrorKind kind, string detail, int status, string message) : base(message)
    {
        Kind = kind; Detail = detail; Status = status;
    }

    public static DeviceException NotAllowed(string p) => new(DeviceErrorKind.NotAllowed, p, 0, $"Refusing non-allow-listed device path: {p}");
    public static DeviceException NoHost() => new(DeviceErrorKind.NoHost, "", 0, "No device address set. Add the Tonefinder's IP in Settings > Device.");
    public static DeviceException Timeout(string p) => new(DeviceErrorKind.Timeout, p, 0, $"Timed out ({p})");
    public static DeviceException Http(int s, string p) => new(DeviceErrorKind.Http, p, s, $"HTTP {s} for {p}");
    public static DeviceException BadResponse(string p) => new(DeviceErrorKind.BadResponse, p, 0, $"Malformed HTTP response ({p})");
    public static DeviceException Connection(string m) => new(DeviceErrorKind.Connection, m, 0, m);
    public static DeviceException Empty(string p) => new(DeviceErrorKind.Empty, p, 0, $"Empty response ({p})");

    public bool SameAs(DeviceException o) => Kind == o.Kind && Detail == o.Detail && Status == o.Status;
}

/// Anything that can list and fetch captures (the real device, or a test double).
public interface IDeviceSource
{
    Task<List<DeviceFile>> ListAsync(CancellationToken ct = default);
    Task<byte[]> DownloadAsync(string name, CancellationToken ct = default);
}

/// A device that can also delete files (the real Tonefinder, or a test double).
public interface IDeletingDeviceSource : IDeviceSource
{
    Task DeleteFileAsync(string name, CancellationToken ct = default);
}

/// Tonefinder client.
///
/// The device's web UI also exposes firmware upgrade, delete, reset and clock-sync endpoints.
/// This client issues GET requests only for the file listing and for individual `.txt` captures.
/// The single write it can make is deleting one named `.txt` capture (`DeleteFileAsync`), which the app
/// only calls after the user confirms and a verified local backup exists. Upgrade, reset, OTA and
/// clock sync are never called; any other path is refused before any network traffic happens.
///
/// It speaks HTTP/1.0 over a raw TCP connection (TcpClient) rather than HttpClient,
/// because capture names may contain '#'. URL APIs treat '#' as a fragment or encode it as
/// '%23', which the device rejects; it only serves a literal '#'.
/// The login page on the device is client-side JavaScript only, so no credentials are sent.
public sealed partial class DeviceClient : IDeletingDeviceSource
{
    public const string ListingPath = "/serverFiles";
    /// The device's delete form: `<form method='POST' action='/delete'><input name='delete'>`.
    public const string DeletePath = "/delete";

    public string Host { get; set; }
    public int Port { get; set; }
    public double ListTimeout { get; set; }
    public double DownloadTimeout { get; set; }
    public int Retries { get; set; }

    public DeviceClient(string host, int port = 80, double listTimeout = 5, double downloadTimeout = 15, int retries = 1)
    {
        Host = TonefinderParser.TrimWs(host);
        Port = port;
        ListTimeout = listTimeout;
        DownloadTimeout = downloadTimeout;
        Retries = retries;
    }

    public DeviceClient(AppConfig c)
        : this(CleanHost(c.DeviceHost), c.DevicePort, c.ListTimeoutSeconds, c.DownloadTimeoutSeconds, c.Retries) { }

    /// Accepts "192.168.1.20", "http://192.168.1.20/" etc. and returns the bare host.
    public static string CleanHost(string s)
    {
        var h = s.Trim();
        var r = h.IndexOf("://", StringComparison.Ordinal);
        if (r >= 0) h = h[(r + 3)..];
        var slash = h.IndexOf('/');
        if (slash >= 0) h = h[..slash];
        var colon = h.LastIndexOf(':');
        if (colon >= 0 && !h.Contains(']') && h.Count(c => c == ':') == 1) h = h[..colon];
        return h;
    }

    /// Deletes one capture file on the device. `name` must be a bare `.txt` file name.
    /// Returns once the device has answered; callers should re-list to confirm it is gone.
    public async Task DeleteFileAsync(string name, CancellationToken ct = default)
    {
        AssertAllowed("/" + name); // same shape rules as a capture download
        if (Host.Length == 0) throw DeviceException.NoHost();
        var body = "delete=" + FormEncode(name);
        var request = $"POST {DeletePath} HTTP/1.0\r\nHost: {Host}\r\nUser-Agent: PickupLab\r\n"
            + $"Content-Type: application/x-www-form-urlencoded\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\nConnection: close\r\n\r\n" + body;
        var raw = await RawHttp.ExchangeAsync(Host, ClampPort(Port), Encoding.UTF8.GetBytes(request), DownloadTimeout, $"delete {name}", ct);
        RawHttp.CheckStatus(raw, $"delete {name}");
    }

    /// application/x-www-form-urlencoded value encoding (Swift: alphanumerics plus "-._*" kept, space as "+").
    public static string FormEncode(string s)
    {
        var sb = new StringBuilder();
        Span<byte> buf = stackalloc byte[4];
        foreach (var rune in s.EnumerateRunes())
        {
            if (IsUnreserved(rune)) { sb.Append(rune.ToString()); continue; }
            var n = rune.EncodeToUtf8(buf);
            for (var i = 0; i < n; i++) sb.Append('%').Append(buf[i].ToString("X2", CultureInfo.InvariantCulture));
        }
        return sb.ToString().Replace("%20", "+");
    }

    /// Foundation's `CharacterSet.alphanumerics` (Unicode letters, marks and numbers) plus "-._*".
    static bool IsUnreserved(Rune r)
    {
        if (r.Value is '-' or '.' or '_' or '*') return true;
        return Rune.GetUnicodeCategory(r) switch
        {
            UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter or UnicodeCategory.TitlecaseLetter
                or UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter
                or UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark
                or UnicodeCategory.DecimalDigitNumber or UnicodeCategory.LetterNumber or UnicodeCategory.OtherNumber => true,
            _ => false,
        };
    }

    [GeneratedRegex(@"^/[^/?\s\\]+\.txt$", RegexOptions.IgnoreCase)] private static partial Regex CapturePath();

    public static void AssertAllowed(string path)
    {
        if (path == ListingPath) return;
        var ok = CapturePath().IsMatch(path);
        if (ok && !path.Contains("..") && !path.Contains('\r') && !path.Contains('\n')) return;
        throw DeviceException.NotAllowed(path);
    }

    public async Task<List<DeviceFile>> ListAsync(CancellationToken ct = default)
    {
        var data = await GetAsync(ListingPath, ListTimeout, ct);
        return ListingParser.Parse(Encoding.UTF8.GetString(data));
    }

    public async Task<byte[]> DownloadAsync(string name, CancellationToken ct = default)
    {
        var attempt = 0;
        while (true)
        {
            try
            {
                var d = await GetAsync("/" + name, DownloadTimeout, ct);
                if (d.Length == 0) throw DeviceException.Empty(name);
                return d;
            }
            catch (DeviceException e) when (e.Kind == DeviceErrorKind.NotAllowed && e.Detail == "/" + name)
            {
                throw;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                attempt++;
                if (attempt > Math.Max(0, Retries)) throw;
                // The ESP32 serves one connection at a time; pause before retrying.
                await Task.Delay(750, ct);
            }
        }
    }

    /// GET `path` verbatim. Only allow-listed paths are permitted.
    internal async Task<byte[]> GetAsync(string path, double timeout, CancellationToken ct)
    {
        AssertAllowed(path);
        if (Host.Length == 0) throw DeviceException.NoHost();
        var request = $"GET {path} HTTP/1.0\r\nHost: {Host}\r\nUser-Agent: PickupLab\r\nAccept: */*\r\nConnection: close\r\n\r\n";
        var raw = await RawHttp.ExchangeAsync(Host, ClampPort(Port), Encoding.UTF8.GetBytes(request), timeout, path, ct);
        return RawHttp.ParseResponse(raw, path);
    }

    static int ClampPort(int p) => Math.Clamp(p, 0, 65535);
}

internal static class RawHttp
{
    /// Human-readable connection error.
    internal static string Explain(SocketException e) => e.SocketErrorCode switch
    {
        SocketError.NetworkDown or SocketError.NetworkUnreachable or SocketError.HostUnreachable =>
            "The device's network can't be reached. Check that this computer is on the same network as the Tonefinder, then sync again.",
        SocketError.ConnectionRefused => "The device refused the connection. Check the address and port.",
        SocketError.TimedOut => "The device did not answer. Is it switched on and on the same network?",
        _ => e.Message,
    };

    /// Sends `request`, reads until the server closes the connection, and returns the raw bytes.
    /// One deadline covers connecting, sending and reading, as in the Swift client.
    internal static async Task<byte[]> ExchangeAsync(string host, int port, byte[] request, double timeout, string label, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(Math.Max(0, timeout)));
        var token = deadline.Token;
        using var client = new TcpClient();
        var buffer = new MemoryStream();
        try
        {
            await client.ConnectAsync(host, port, token);
            var stream = client.GetStream();
            try
            {
                await stream.WriteAsync(request, token);
                await stream.FlushAsync(token);
            }
            catch (IOException e) { throw DeviceException.Connection(e.InnerException?.Message ?? e.Message); }
            var chunk = new byte[65536];
            while (true)
            {
                int n;
                try { n = await stream.ReadAsync(chunk, token); }
                catch (IOException e) when (e.InnerException is SocketException { SocketErrorCode: SocketError.ConnectionReset } && buffer.Length > 0)
                {
                    break; // the device sometimes resets instead of closing; keep what arrived
                }
                catch (IOException e) { throw DeviceException.Connection(e.InnerException?.Message ?? e.Message); }
                if (n == 0) break;
                buffer.Write(chunk, 0, n);
                // Done as soon as the body reaches its Content-Length: no need to wait for the device to close.
                if (CompleteLength(buffer.GetBuffer().AsSpan(0, (int)buffer.Length)) is { } total && buffer.Length >= total)
                    return buffer.GetBuffer().AsSpan(0, total).ToArray();
            }
            return buffer.ToArray();
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw DeviceException.Timeout($"{label}, {(int)timeout} s");
        }
        catch (SocketException e)
        {
            throw DeviceException.Connection(Explain(e));
        }
    }

    /// Total bytes of a response once its headers have arrived and give a Content-Length (and it isn't chunked);
    /// null while the headers are incomplete or the length can only be known when the connection closes.
    internal static int? CompleteLength(ReadOnlySpan<byte> raw)
    {
        var end = raw.IndexOf("\r\n\r\n"u8);
        if (end < 0) return null;
        int? len = null;
        foreach (var l in Encoding.UTF8.GetString(raw[..end]).Split("\r\n").Skip(1))
        {
            var i = l.IndexOf(':');
            if (i < 0) continue;
            var name = l[..i].ToLowerInvariant();
            var value = l[(i + 1)..].Trim(' ', '\t');
            if (name == "transfer-encoding") return null;
            if (name == "content-length") len = int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var v) ? v : null;
        }
        if (len is not { } n || n < 0) return null;
        return end + 4 + n;
    }

    /// Accepts any 2xx or 3xx answer (the device may redirect back to its menu after a delete).
    internal static void CheckStatus(byte[] raw, string label)
    {
        if (raw.Length == 0) return; // some firmwares just close the connection
        var text = Encoding.UTF8.GetString(raw, 0, Math.Min(64, raw.Length));
        var line = text.Split("\r\n")[0];
        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || !TryInt(parts[1], out var code)) throw DeviceException.BadResponse(label);
        if (code < 200 || code >= 400) throw DeviceException.Http(code, label);
    }

    static bool TryInt(string s, out int v) =>
        int.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out v);

    static readonly byte[] HeaderEnd = "\r\n\r\n"u8.ToArray();
    static readonly byte[] Crlf = "\r\n"u8.ToArray();

    internal static byte[] ParseResponse(byte[] raw, string label)
    {
        var r = raw.AsSpan().IndexOf(HeaderEnd);
        if (r < 0)
        {
            if (raw.Length == 0) throw DeviceException.Empty(label);
            throw DeviceException.BadResponse(label);
        }
        var head = Encoding.UTF8.GetString(raw, 0, r);
        var body = raw[(r + HeaderEnd.Length)..];
        var lines = head.Split("\r\n");
        var status = lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (status.Length < 2 || !TryInt(status[1], out var code)) throw DeviceException.BadResponse(label);
        if (code != 200) throw DeviceException.Http(code, label);
        var headers = new Dictionary<string, string>();
        foreach (var l in lines.Skip(1))
        {
            var i = l.IndexOf(':');
            if (i >= 0) headers[l[..i].ToLowerInvariant()] = TonefinderParser.TrimWs(l[(i + 1)..]);
        }
        if (headers.TryGetValue("transfer-encoding", out var te) && te.Contains("chunked", StringComparison.OrdinalIgnoreCase))
            body = Dechunk(body, label);
        else if (headers.TryGetValue("content-length", out var cl) && TryInt(cl, out var len) && len >= 0 && body.Length > len)
            body = body[..len];
        return body;
    }

    internal static byte[] Dechunk(byte[] d, string label)
    {
        var out_ = new MemoryStream();
        var i = 0;
        while (i < d.Length)
        {
            var rel = d.AsSpan(i).IndexOf(Crlf);
            if (rel < 0) throw DeviceException.BadResponse(label);
            var lineEnd = i + rel;
            var sizeStr = Encoding.UTF8.GetString(d, i, lineEnd - i).Split(';')[0];
            if (!int.TryParse(TonefinderParser.TrimWs(sizeStr), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var size)
                || size < 0)
                throw DeviceException.BadResponse(label);
            if (size == 0) break;
            var start = lineEnd + Crlf.Length;
            var end = (int)Math.Min((long)start + size, d.Length);
            out_.Write(d, start, end - start);
            i = (int)Math.Min((long)end + 2, d.Length);
        }
        return out_.ToArray();
    }
}
