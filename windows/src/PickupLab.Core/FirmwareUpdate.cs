// C# counterpart of Sources/PickupLabCore/FirmwareUpdate.swift.
using System.Diagnostics;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PickupLab.Core;

// Installing Tonefinder software from Pickup Lab, only when the user presses Update device.
//
// It does what the Tonefinder's own update page does: one form upload to /update. How the device handles that was read
// from the code of versions 42, 3.0.1 and 3.0.2, which are the same here: it refuses while busy; writes to the slot it
// isn't running from; keeps back the first bytes until everything has arrived; checks the length and the image's own
// checksum; and only then selects the new slot, answers, and restarts by itself. An upload that is cut off or damaged
// leaves the software it is running as it was. notes/tonefinder-update.md has the details.

/// Tonefinder software that is exactly the file this version of Pickup Lab was made for. There is no other way to make
/// one, and `FirmwareUpdater` sends nothing else.
public sealed class FirmwareImage
{
    readonly byte[] _data;
    public ReadOnlyMemory<byte> Data => _data;

    public FirmwareImage(byte[] data) : this(data, Firmware.Size, Firmware.Sha256) { }

    internal FirmwareImage(byte[] data, int size, string sha256)
    {
        _data = (byte[])data.Clone(); // nobody else can change it after the check
        if (_data.Length != size || Convert.ToHexStringLower(SHA256.HashData(_data)) != sha256) throw FirmwareUpdateException.WrongFile();
    }

    /// The file, downloaded and checked. A copy that was downloaded before is checked again before it's used.
    public static async Task<FirmwareImage> FetchAsync(string folder, CancellationToken ct = default)
    {
        var file = Path.Combine(folder, Firmware.FileName);
        try { if (File.Exists(file)) return new(await File.ReadAllBytesAsync(file, ct)); }
        catch (Exception e) when (e is FirmwareUpdateException or IOException or UnauthorizedAccessException) { }
        byte[] data;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(120) };
            using var r = await http.GetAsync(Firmware.Download, ct);
            if ((int)r.StatusCode != 200) throw FirmwareUpdateException.Download($"The server answered {(int)r.StatusCode}.");
            data = await r.Content.ReadAsByteArrayAsync(ct);
        }
        catch (Exception e) when (e is HttpRequestException or IOException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            throw FirmwareUpdateException.Download(e.Message);
        }
        var image = new FirmwareImage(data);
        try
        {
            Directory.CreateDirectory(folder);
            await File.WriteAllBytesAsync(file, data, ct);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return image;
    }
}

public sealed class FirmwareUpdateException(string message) : Exception(message)
{
    internal static FirmwareUpdateException Download(string why) => new($"The new software couldn't be downloaded. Nothing was sent to the Tonefinder. {why}");
    internal static FirmwareUpdateException WrongFile() => new("The downloaded file isn't the one Pickup Lab expects, so it wasn't used. Nothing was sent to the Tonefinder.");
    internal static FirmwareUpdateException NotSupported(string v) => new($"Pickup Lab can't update this Tonefinder by itself ({(v.Length == 0 ? "it doesn't say which software it has" : v)}). Follow the steps below instead. Nothing was sent to it.");
    internal static FirmwareUpdateException Busy() => new("The Tonefinder is busy or holds a measurement. Finish that first. Nothing was sent to it.");
    internal static FirmwareUpdateException Interrupted() => new("The upload was cut off, so nothing was installed. The Tonefinder keeps the software it has. Check that it's on and close to the Wi-Fi, then try again.");
}

/// What the Tonefinder says about its software at /firmware_status.
public sealed record DeviceSoftware(string Version, string Running, string Boot)
{
    /// Whether it has the Direct Control pages. Without them it can't say whether it's free, but it refuses an upload
    /// itself while it's busy.
    internal bool HasDirectControl => Version.Contains("_DIRECT_CONTROL_", StringComparison.Ordinal);

    /// What Pickup Lab shows for software that is too old, "TF_42", or null if it's new enough.
    internal FirmwareState? TooOld
    {
        get
        {
            var m = System.Text.RegularExpressions.Regex.Match(Version, @"\A(TF_[0-9]{1,4})(?:_DIRECT_CONTROL_([0-9_]+))?\z");
            if (!m.Success) return new("");
            var state = new FirmwareState(m.Groups[2].Value.Replace('_', '.'), m.Groups[1].Value);
            return state.IsCurrent ? null : state;
        }
    }

    /// Only over software whose update code has been read, and with nothing else waiting for a restart.
    public bool CanBeUpdated => Firmware.UpdatesFrom.Contains(Version) && Running is ("app0" or "app1") && Running == Boot;

    internal static DeviceSoftware? Read(byte[] body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            string? Text(string k) => doc.RootElement.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            return doc.RootElement.ValueKind == JsonValueKind.Object && Text("version") is { } a && Text("running") is { } b && Text("boot") is { } c ? new(a, b, c) : null;
        }
        catch (JsonException) { return null; }
    }
}

public enum FirmwareReplyKind
{
    /// Checked and selected by the Tonefinder, which is now restarting.
    Accepted,
    /// Not installed, in the Tonefinder's own words.
    Refused,
    /// Everything was sent, but no answer came. Its version after a restart tells.
    NoAnswer,
}
public sealed record FirmwareReply(FirmwareReplyKind Kind, string Reason = "");

public interface IFirmwareDevice
{
    Task<DeviceSoftware> SoftwareAsync();
    /// Whether it's free. Only for software with Direct Control.
    Task<bool> IsFreeAsync();
    Task<FirmwareState> FirmwareAsync();
    Task<FirmwareReply> SendAsync(FirmwareImage image, Action<double> progress);
}

/// Talks to the update page. Nothing else in the app can.
public sealed class FirmwareUpdater(string host, int port) : IFirmwareDevice
{
    internal const string StatusPath = "/firmware_status", UpdatePath = "/update";
    readonly string _host = DeviceClient.CleanHost(host);
    readonly DirectControlClient _control = new(host, port);
    /// Time without any progress before it gives up. Four times as long once the last piece is handed to the system,
    /// which can hold much of the file while a slow Tonefinder is still receiving and checking it.
    internal TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(60);

    public FirmwareUpdater(AppConfig c) : this(c.DeviceHost, c.DevicePort) { }

    public Task<FirmwareState> FirmwareAsync() => _control.FirmwareAsync();

    public async Task<bool> IsFreeAsync() => await _control.StatusAsync() is { State: DirectState.Idle, Busy: false };

    public Task<DeviceSoftware> SoftwareAsync() => SoftwareAsync(10, default);

    internal async Task<DeviceSoftware> SoftwareAsync(double timeout, CancellationToken ct)
    {
        if (_host.Length == 0) throw DeviceException.NoHost();
        var request = $"GET {StatusPath} HTTP/1.0\r\nHost: {_host}\r\nUser-Agent: PickupLab\r\nAccept: */*\r\nConnection: close\r\n\r\n";
        var raw = await RawHttp.ExchangeAsync(_host, port, Encoding.UTF8.GetBytes(request), timeout, StatusPath, ct);
        try { return DeviceSoftware.Read(RawHttp.ParseResponse(raw, StatusPath)) ?? throw FirmwareUpdateException.NotSupported(""); }
        catch (DeviceException e) when (e is { Kind: DeviceErrorKind.Http, Status: < 500 }) { throw FirmwareUpdateException.NotSupported(""); }
    }

    /// The same form a browser sends from the Tonefinder's update page.
    internal static byte[] Request(string host, ReadOnlySpan<byte> image, string boundary)
    {
        var start = $"--{boundary}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"{Firmware.FileName}\"\r\nContent-Type: application/octet-stream\r\n\r\n";
        var end = $"\r\n--{boundary}--\r\n";
        var head = $"POST {UpdatePath} HTTP/1.1\r\nHost: {host}\r\nUser-Agent: PickupLab\r\nAccept: */*\r\n"
            + $"Content-Type: multipart/form-data; boundary={boundary}\r\nContent-Length: {start.Length + image.Length + end.Length}\r\nConnection: close\r\n\r\n";
        return [.. Encoding.ASCII.GetBytes(head + start), .. image, .. Encoding.ASCII.GetBytes(end)];
    }

    /// Sends the software, once.
    public async Task<FirmwareReply> SendAsync(FirmwareImage image, Action<double> progress)
    {
        if (_host.Length == 0) throw DeviceException.NoHost();
        string boundary;
        do boundary = "----PickupLab" + Guid.NewGuid().ToString("N");
        while (image.Data.Span.IndexOf(Encoding.ASCII.GetBytes(boundary)) >= 0);
        var bytes = Request(_host, image.Data.Span, boundary);
        var sent = 0;
        using var quiet = new CancellationTokenSource();
        try
        {
            using var client = new TcpClient { SendBufferSize = 16384 }; // so the progress shown is close to what has arrived
            quiet.CancelAfter(Patience);
            await client.ConnectAsync(_host, port, quiet.Token);
            var stream = client.GetStream();
            // Listens while it sends: a refusal can come before the end.
            var answer = ReadAsync(stream, quiet.Token);
            try
            {
                while (sent < bytes.Length && !answer.IsCompleted)
                {
                    var n = Math.Min(16384, bytes.Length - sent);
                    await stream.WriteAsync(bytes.AsMemory(sent, n), quiet.Token);
                    sent += n;
                    quiet.CancelAfter(sent == bytes.Length ? 4 * Patience : Patience);
                    progress((double)sent / bytes.Length);
                }
            }
            catch (IOException) when (answer.IsCompletedSuccessfully && answer.Result.Length > 0) { }
            catch { _ = answer.ContinueWith(t => t.Exception, TaskScheduler.Default); throw; }
            var raw = await answer;
            if (raw.Length > 0) return Reply(raw);
        }
        // Not one byte left: an ordinary connection problem.
        catch (OperationCanceledException) when (sent == 0) { throw DeviceException.Timeout("update"); }
        catch (SocketException e) when (sent == 0) { throw DeviceException.Connection(RawHttp.Explain(e)); }
        catch (Exception e) when (e is OperationCanceledException or IOException or SocketException) { }
        // Everything left: the answer was lost.
        return sent == bytes.Length ? new(FirmwareReplyKind.NoAnswer) : throw FirmwareUpdateException.Interrupted();
    }

    static async Task<byte[]> ReadAsync(NetworkStream stream, CancellationToken ct)
    {
        var got = new MemoryStream();
        var chunk = new byte[4096];
        while (true)
        {
            int n;
            try { n = await stream.ReadAsync(chunk, ct); }
            catch (IOException) when (got.Length > 0) { break; } // reset instead of closed; keep what arrived
            if (n == 0) break;
            got.Write(chunk, 0, n);
            if (RawHttp.CompleteLength(got.GetBuffer().AsSpan(0, (int)got.Length)) is { } total && got.Length >= total) break;
        }
        return got.ToArray();
    }

    internal static FirmwareReply Reply(byte[] raw)
    {
        var text = Encoding.UTF8.GetString(raw);
        var i = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
        if (i < 0 || text.Split(' ') is not [_, var c, ..] || !int.TryParse(c, out var code)) return new(FirmwareReplyKind.NoAnswer);
        var body = text[(i + 4)..].Trim();
        if (code == 200 && body.StartsWith("OK: image verified and selected", StringComparison.Ordinal)) return new(FirmwareReplyKind.Accepted);
        return new(FirmwareReplyKind.Refused, body.Length is 0 or > 200 || body.Contains('<') ? $"HTTP {code}" : body);
    }
}

public enum FirmwareStep { Checking, Downloading, Sending, Restarting }

public enum FirmwareOutcomeKind
{
    Updated,
    /// It answered that it didn't install it.
    Refused,
    /// It's back with its old software.
    Unchanged,
    /// It hasn't been seen since.
    Silent,
}
public sealed record FirmwareOutcome(FirmwareOutcomeKind Kind, string Reason = "");

/// The whole update, in order. Each step has to succeed before the next, and nothing is repeated.
/// `settle`: how long to leave it alone after sending. It restarts a moment after it answers.
public sealed class FirmwareInstall(IFirmwareDevice device, TimeSpan? settle = null, TimeSpan? poll = null, TimeSpan? limit = null)
{
    public async Task<FirmwareOutcome> RunAsync(Func<Task<FirmwareImage>> image, Action<FirmwareStep, double> step)
    {
        step(FirmwareStep.Checking, 0);
        var now = await device.SoftwareAsync();
        if (!now.CanBeUpdated) throw FirmwareUpdateException.NotSupported(now.Version);
        if (now.HasDirectControl && !await device.IsFreeAsync()) throw FirmwareUpdateException.Busy();
        step(FirmwareStep.Downloading, 0);
        var file = await image();
        step(FirmwareStep.Sending, 0);
        var reply = await device.SendAsync(file, p => step(FirmwareStep.Sending, p));
        if (reply.Kind == FirmwareReplyKind.Refused) return new(FirmwareOutcomeKind.Refused, reply.Reason);
        step(FirmwareStep.Restarting, 0);
        var clock = Stopwatch.StartNew();
        await Task.Delay(settle ?? TimeSpan.FromSeconds(10));
        while (clock.Elapsed < (limit ?? TimeSpan.FromSeconds(300)))
        {
            try
            {
                var state = await device.FirmwareAsync();
                if (state.IsCurrent) return new(FirmwareOutcomeKind.Updated);
                if (state.IsOutdated) return new(FirmwareOutcomeKind.Unchanged);
            }
            catch (DeviceException) { } // still restarting
            await Task.Delay(poll ?? TimeSpan.FromSeconds(3));
        }
        return new(FirmwareOutcomeKind.Silent);
    }
}
