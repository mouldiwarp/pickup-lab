// C# counterpart of Sources/PickupLabCore/DirectControl.swift.
//
// Starts a measurement on the Tonefinder and brings the result in, using Tonefinder's Direct Control firmware
// (protocol 2). Three paths only: status, start and acknowledge. The device turns its Wi-Fi off while it measures, so
// after a start there is no answer until it has finished. Only its touchscreen can stop a measurement.
//
// The rule that matters: a start is sent once and never again. If its answer is lost, the job's id says what happened.
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace PickupLab.Core;

public enum DirectState { Idle, Queued, Running, Completed, Failed }

[JsonConverter(typeof(JsonStringEnumConverter<DirectMode>))]
public enum DirectMode
{
    /// Full test of a pickup on the bench.
    [JsonStringEnumMemberName("pickup")] Pickup,
    /// Guitar test, through the installed pickup's own controls.
    [JsonStringEnumMemberName("guitar")] Guitar,
}

/// The Tonefinder answered, but not as the Direct Control firmware does.
public sealed class DirectControlUnsupportedException()
    : Exception("Pickup Lab can't use Direct Control with this Tonefinder's software. Check that both are up to date.");

/// What the Tonefinder says about its current or last Direct Control job.
/// `Boot` is new each time the device starts, so a restart can be told from a finished job.
/// `Version` is the Tonefinder's software, "3.0.2", or empty when it doesn't say, as before 3.0.2.
public sealed record DirectStatus(string Boot, DirectState State, string Id = "", DirectMode? Mode = null, string File = "", bool Busy = false,
                                  string Version = "")
{
    /// Refuses anything that isn't exactly protocol 2, so another firmware is never sent a start.
    public static DirectStatus Read(byte[] data)
    {
        try
        {
            using var doc = JsonDocument.Parse(data);
            var o = doc.RootElement;
            string Text(string k) => o.TryGetProperty(k, out var v) && v.ValueKind != JsonValueKind.Null ? v.GetString()! : "";
            DirectState? state = Text("state") switch
            {
                "idle" => DirectState.Idle, "queued" => DirectState.Queued, "running" => DirectState.Running,
                "completed" => DirectState.Completed, "failed" => DirectState.Failed, _ => null,
            };
            DirectMode? mode = Text("mode") switch { "pickup" => DirectMode.Pickup, "guitar" => DirectMode.Guitar, _ => null };
            if (o.GetProperty("protocol").GetInt32() == 2 && state is { } st)
            {
                var s = new DirectStatus(Text("boot"), st, Text("id"), mode, Text("file"), o.GetProperty("busy").GetBoolean(),
                    o.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "");
                if (DirectControlClient.IsHex(s.Boot, 16) && (st == DirectState.Idle || (DirectControlClient.IsHex(s.Id, 32) && mode is not null))
                    && (st != DirectState.Completed || DirectControlClient.IsCaptureFile(s.File))) return s;
            }
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException) { }
        throw new DirectControlUnsupportedException();
    }
}

/// One measurement asked for by this app. Saved before the start is sent, so it survives a crash.
/// `Name` is without ".txt", and empty when the job was found on the device and it hasn't said.
public sealed record DirectJob(
    [property: JsonPropertyName("boot")] string Boot,
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("mode")] DirectMode Mode,
    [property: JsonPropertyName("name")] string Name)
{
    public static string NewId() => Guid.NewGuid().ToString("N");
}

public interface IDirectControl
{
    Task<DirectStatus> StatusAsync(CancellationToken ct = default);
    Task<DirectStatus> StartAsync(DirectJob job);
    Task<DirectStatus> AcknowledgeAsync(string boot, string id);
}

/// The three Direct Control requests. Separate from `DeviceClient`, whose own list of allowed paths stays as it was.
public sealed partial class DirectControlClient(string host, int port = 80) : IDirectControl
{
    public const string StatusPath = "/pickupLab/control";
    public const string StartPath = "/pickupLab/start";
    public const string AcknowledgePath = "/pickupLab/ack";
    public const double Timeout = 6;
    /// Files the Tonefinder has room for.
    public const int DeviceCapacity = 100;
    public const string NameRule = "Use 1 to 20 letters, numbers, underscores or hyphens, without .txt.";

    public string Host { get; } = DeviceClient.CleanHost(host);
    public int Port { get; } = port;
    public DirectControlClient(AppConfig c) : this(c.DeviceHost, c.DevicePort) { }

    [GeneratedRegex(@"\A[A-Za-z0-9_-]{1,20}\z")] private static partial Regex Allowed();
    [GeneratedRegex(@"\A(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] private static partial Regex Reserved();

    /// Also refuses names Windows can't use for a file.
    public static bool IsCaptureName(string s) => Allowed().IsMatch(s) && !Reserved().IsMatch(s);
    internal static bool IsCaptureFile(string s) => s.EndsWith(".txt", StringComparison.Ordinal) && IsCaptureName(s[..^4]);
    internal static bool IsHex(string s, int n) => s.Length == n && s.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    public Task<DirectStatus> StatusAsync(CancellationToken ct = default) => ExchangeAsync(StatusPath, null, ct);

    /// Can't be cancelled: once the request may have left, only its answer or the status can say what happened.
    public Task<DirectStatus> StartAsync(DirectJob job)
    {
        if (!IsHex(job.Boot, 16) || !IsHex(job.Id, 32) || !IsCaptureName(job.Name)) throw new ArgumentException(NameRule);
        return ExchangeAsync(StartPath, $"boot={job.Boot}&id={job.Id}&mode={(job.Mode == DirectMode.Guitar ? "guitar" : "pickup")}&name={job.Name}", default);
    }

    public Task<DirectStatus> AcknowledgeAsync(string boot, string id)
    {
        if (!IsHex(boot, 16) || !IsHex(id, 32)) throw new DirectControlUnsupportedException();
        return ExchangeAsync(AcknowledgePath, $"boot={boot}&id={id}", default);
    }

    /// Which software the Tonefinder has: the first thing asked on connecting. Software without the page, or without a
    /// version on it, is too old. A Tonefinder closes the connection without a word when it doesn't have a page, so silence
    /// here doesn't mean it's off: `/firmware_status`, which TF_42 has too, then says which software it is. That page only
    /// ever shows that software is too old, never that it's new enough. Throws when the Tonefinder can't be reached.
    public async Task<FirmwareState> FirmwareAsync(double timeout = Timeout, CancellationToken ct = default)
    {
        DeviceException? silence = null;
        try
        {
            var state = FirmwareState.Read(RawHttp.ParseResponse(await SendAsync(StatusPath, null, timeout, ct), StatusPath));
            if (state.Version != "") return state;
        }
        catch (DeviceException e) when (e is { Kind: DeviceErrorKind.Http, Status: < 500 }) { }
        catch (DeviceException e) when (e.Kind is DeviceErrorKind.Empty or DeviceErrorKind.BadResponse or DeviceErrorKind.Connection) { silence = e; }
        DeviceSoftware? installed = null;
        try { installed = await new FirmwareUpdater(Host, Port).SoftwareAsync(timeout, ct); }
        catch (Exception e) when (e is DeviceException or FirmwareUpdateException) { }
        if (installed is not null)
        {
            if (installed.TooOld is { } older) return older;
            if (silence is not null) throw silence; // new enough, so the page is only missing for the moment
        }
        else if (silence is not null)
        {
            // Even older software may have neither page. If it lists its files, it's there.
            if (silence.Kind != DeviceErrorKind.Empty) throw silence;
            try { await new DeviceClient(Host, Port, listTimeout: timeout).ListAsync(ct); }
            catch (DeviceException) { throw silence; }
        }
        return new("");
    }

    async Task<DirectStatus> ExchangeAsync(string path, string? body, CancellationToken ct)
    {
        var raw = await SendAsync(path, body, Timeout, ct);
        try { return DirectStatus.Read(RawHttp.ParseResponse(raw, path)); }
        // Older firmware has no such page.
        catch (DeviceException e) when (e is { Kind: DeviceErrorKind.Http, Status: 404 }) { throw new DirectControlUnsupportedException(); }
        catch (DeviceException e) when (e is { Kind: DeviceErrorKind.Http, Status: 400 or 409 }) { throw new DirectControlRefusedException(Reason(raw)); }
    }

    async Task<byte[]> SendAsync(string path, string? body, double timeout, CancellationToken ct)
    {
        if (Host.Length == 0 || Port is < 1 or > 65535) throw DeviceException.NoHost();
        var request = $"{(body is null ? "GET" : "POST")} {path} HTTP/1.0\r\nHost: {Host}\r\nUser-Agent: PickupLab\r\nConnection: close\r\n"
            + (body is null ? "\r\n" : $"Content-Type: application/x-www-form-urlencoded\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\n\r\n{body}");
        return await RawHttp.ExchangeAsync(Host, Port, Encoding.UTF8.GetBytes(request), timeout, path, ct);
    }

    /// The sentence a refusal came with, e.g. "Connect the exciter before measuring." Null unless it's one short line of text.
    internal static string? Reason(byte[] raw)
    {
        var end = raw.AsSpan().IndexOf("\r\n\r\n"u8);
        if (end < 0) return null;
        var s = Encoding.UTF8.GetString(raw, end + 4, raw.Length - end - 4).Trim();
        return s.Length is >= 1 and <= 120 && s.All(c => c is >= ' ' and <= '~') && char.IsAsciiLetter(s[0]) ? s : null;
    }
}

/// The Tonefinder said no (400 or 409), in its own words if it gave any.
public sealed class DirectControlRefusedException(string? reason) : Exception(reason is null
    ? "The Tonefinder refused to start. Check that the exciter is connected and the device is free."
    : $"The Tonefinder didn't start. It says: {reason}");

/// How a measurement ended.
public enum DirectOutcome
{
    /// Saved in the library.
    Completed,
    /// Stopped on the touchscreen, or failed. Nothing was recorded.
    Stopped,
    /// The Tonefinder has no trace of it.
    NotRecorded,
    /// A file without complete curves.
    Unusable,
    /// Still no answer. It may be measuring; look again later.
    Waiting,
}

/// Whether a measurement can start: `Boot` is set when it can, else `NameTaken`, or `Problem` says why not.
public sealed record DirectReady(string? Boot = null, bool NameTaken = false, string? Problem = null);

/// Runs one measurement: checks first, starts once, then waits for the result.
public sealed class DirectMeasurement(IDirectControl control, IDeviceSource files, TimeSpan? poll = null, TimeSpan? limit = null)
{
    readonly TimeSpan _poll = poll ?? TimeSpan.FromSeconds(5);
    readonly TimeSpan _limit = limit ?? TimeSpan.FromMinutes(15);

    static bool Same(string file, string name) => file.Equals(name + ".txt", StringComparison.OrdinalIgnoreCase);

    /// Whether the device can start a measurement under this name. `finishedJob` is the last job whose result is already
    /// in the library: if the device still holds it, because the answer that it arrived was lost, it's cleared first.
    public async Task<DirectReady> PrepareAsync(string name, string? finishedJob = null)
    {
        var s = await control.StatusAsync();
        if (!Firmware.IsEnough(s.Version)) return new(Problem: Firmware.Short);
        if (finishedJob is not null && s.Id == finishedJob && s.State is (DirectState.Completed or DirectState.Failed))
            s = await control.AcknowledgeAsync(s.Boot, s.Id);
        if (s.State != DirectState.Idle)
            return new(Problem: "The Tonefinder holds another measurement. Open Direct Control and press Check Tonefinder first.");
        if (s.Busy) return new(Problem: "The Tonefinder is busy. Finish what it's doing, then try again.");
        var there = await files.ListAsync();
        if (there.Any(f => Same(f.Name, name))) return new(NameTaken: true);
        if (there.Count >= DirectControlClient.DeviceCapacity) return new(Problem: "The Tonefinder is full. Free some space on Device Files.");
        return new(Boot: s.Boot);
    }

    /// Sends the start, once. Returns why the device refused, or null when it accepted or its answer was lost.
    public async Task<string?> StartAsync(DirectJob job)
    {
        try { await control.StartAsync(job); }
        catch (DirectControlRefusedException e) { return e.Message; }
        catch { }
        return null;
    }

    /// Waits for the result and hands it to `save` (file name, contents). The device is told it arrived only once it's
    /// saved, so an error thrown by `save` leaves the result there to fetch again. A zero limit looks once.
    public async Task<DirectOutcome> WaitAsync(DirectJob job, bool justStarted, Func<string, byte[], Task> save, CancellationToken ct = default)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        if (justStarted) await Task.Delay(_poll, ct);
        while (true)
        {
            if (await LookAsync(job, ct) is { } found)
            {
                var outcome = found.Outcome;
                if (found.Data is { } data)
                {
                    if (IsComplete(data, job.Mode)) await save(found.File!, data); else outcome = DirectOutcome.Unusable;
                }
                if (found.Acknowledge is { } s) { try { await control.AcknowledgeAsync(s.Boot, s.Id); } catch { } }
                return outcome;
            }
            if (clock.Elapsed >= _limit) return DirectOutcome.Waiting;
            await Task.Delay(_poll, ct);
        }
    }

    sealed record Found(DirectOutcome Outcome, string? File = null, byte[]? Data = null, DirectStatus? Acknowledge = null);

    /// One look. Null when there's nothing to say yet, which includes the device not answering.
    async Task<Found?> LookAsync(DirectJob job, CancellationToken ct)
    {
        try
        {
            var s = await control.StatusAsync(ct);
            if (s.State is DirectState.Queued or DirectState.Running) return null;
            if (s.Boot == job.Boot && s.Id == job.Id)
            {
                if (s.State == DirectState.Failed) return new(DirectOutcome.Stopped, Acknowledge: s);
                if (s.State == DirectState.Completed) return new(DirectOutcome.Completed, s.File, await files.DownloadAsync(s.File, ct), s);
            }
            if (s.Busy) return null;
            // It restarted, or no longer holds the job. The name was free before the start, so a file by it is this one.
            if (job.Name.Length == 0 || (await files.ListAsync(ct)).FirstOrDefault(f => Same(f.Name, job.Name)) is not { } file)
                return new(DirectOutcome.NotRecorded);
            return new(DirectOutcome.Completed, file.Name, await files.DownloadAsync(file.Name, ct));
        }
        catch { ct.ThrowIfCancellationRequested(); return null; }
    }

    /// A pickup test needs both curves; a guitar test only has the loaded one.
    internal static bool IsComplete(byte[] data, DirectMode mode)
    {
        try
        {
            var p = TonefinderParser.Parse(Encoding.UTF8.GetString(data));
            return p.HasLoaded && (mode == DirectMode.Guitar || p.HasUnloaded);
        }
        catch { return false; }
    }
}
