using System.Text;

namespace PickupLab.Core.Tests;

/// A scratch data folder under the system temp directory, removed on dispose (Swift: tempRoot()).
public sealed class TempRoot : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"pickuplab-test-{Guid.NewGuid()}");
    public DataPaths Paths => new(Path);

    public TempRoot() => Directory.CreateDirectory(Path);

    public void Dispose()
    {
        try { Directory.Delete(Path, recursive: true); } catch { }
    }
}

/// In-memory device double (Swift: FakeDevice).
public sealed class FakeDevice(Dictionary<string, byte[]> files) : IDeviceSource
{
    public Dictionary<string, byte[]> Files { get; } = files;
    public List<string> Downloads { get; set; } = [];
    public bool Offline { get; set; }

    public FakeDevice(params string[] fixtures) : this(fixtures.ToDictionary(f => f, Shared.FixtureBytes)) { }

    public Task<List<DeviceFile>> ListAsync(CancellationToken ct = default)
    {
        if (Offline) throw DeviceException.Connection("offline");
        return Task.FromResult(Files.Select(kv => new DeviceFile(kv.Key, kv.Value.Length)).OrderBy(f => f.Name, StringComparer.Ordinal).ToList());
    }

    /// Runs while a download is in progress, to change the library mid-sync.
    public Func<string, Task>? DuringDownload { get; set; }

    public async Task<byte[]> DownloadAsync(string name, CancellationToken ct = default)
    {
        Downloads.Add(name);
        if (DuringDownload is { } d) await d(name);
        return Files[name];
    }
}

public sealed class FakeDeletingDevice(FakeDevice inner) : IDeletingDeviceSource
{
    public FakeDevice Inner { get; } = inner;
    public List<string> Deleted { get; } = [];

    public Task<List<DeviceFile>> ListAsync(CancellationToken ct = default) => Inner.ListAsync(ct);
    public Task<byte[]> DownloadAsync(string name, CancellationToken ct = default) => Inner.DownloadAsync(name, ct);

    public Task DeleteFileAsync(string name, CancellationToken ct = default)
    {
        Deleted.Add(name);
        Inner.Files.Remove(name);
        return Task.CompletedTask;
    }
}

public static class Bytes
{
    public static string Text(byte[] b) => Encoding.UTF8.GetString(b);
    public static byte[] Of(string s) => Encoding.UTF8.GetBytes(s);
}
