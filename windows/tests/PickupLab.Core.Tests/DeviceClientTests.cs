// Ports of DeviceSafetyTests and formEncodingOfHashNames (CoreTests.swift), plus wire tests against a local
// TcpListener on 127.0.0.1 standing in for the Tonefinder. No real device is contacted.
using System.Net;
using System.Net.Sockets;
using System.Text;
using Xunit;

namespace PickupLab.Core.Tests;

public class DeviceSafetyTests
{
    [Fact]
    public void AllowList()
    {
        DeviceClient.AssertAllowed("/serverFiles");
        DeviceClient.AssertAllowed("/G_PAF.txt");
        DeviceClient.AssertAllowed("/GIBSON_BURST2_#1.txt");
        foreach (var bad in new[] { "/", "/serverMenu", "/delete?file=x.txt", "/reset", "/syncDateTime", "/update", "/../x.txt", "/a/b.txt",
                                    "/x.txt?delete=1", "/x.txt\r\nX: y", "/serverFiles2" })
        {
            var e = Assert.Throws<DeviceException>(() => DeviceClient.AssertAllowed(bad));
            Assert.Equal(DeviceErrorKind.NotAllowed, e.Kind);
        }
    }

    [Fact]
    public void CleanHost()
    {
        Assert.Equal("192.168.1.20", DeviceClient.CleanHost(" http://192.168.1.20/ "));
        Assert.Equal("192.168.1.20", DeviceClient.CleanHost("192.168.1.20:8080"));
        Assert.Equal("tonefinder.local", DeviceClient.CleanHost("tonefinder.local"));
    }

    [Fact]
    public void HttpParsing()
    {
        var plain = Bytes.Of("HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\nContent-Length: 5\r\n\r\nhello");
        Assert.Equal(Bytes.Of("hello"), RawHttp.ParseResponse(plain, "x"));
        var chunked = Bytes.Of("HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n\r\n5\r\nhello\r\n6\r\n world\r\n0\r\n\r\n");
        Assert.Equal(Bytes.Of("hello world"), RawHttp.ParseResponse(chunked, "x"));
        var notFound = Bytes.Of("HTTP/1.1 404 Not Found\r\n\r\n");
        var e = Assert.Throws<DeviceException>(() => RawHttp.ParseResponse(notFound, "x"));
        Assert.True(e.SameAs(DeviceException.Http(404, "x")));
    }

    [Fact]
    public void FormEncodingOfHashNames()
    {
        Assert.Equal("GIBSON_BURST2_%231.txt", DeviceClient.FormEncode("GIBSON_BURST2_#1.txt"));
        Assert.Equal("SEYMOUR+-+JB.txt", DeviceClient.FormEncode("SEYMOUR - JB.txt"));
    }
}

/// A one-connection-at-a-time HTTP stand-in on 127.0.0.1. Each accepted connection gets the next scripted reply
/// (null = close without answering). Requests are recorded verbatim.
sealed class LoopbackDevice : IDisposable
{
    readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    readonly Queue<Func<string, byte[]?>> _replies = new();
    readonly Task _loop;
    readonly CancellationTokenSource _stop = new();
    public List<string> Requests { get; } = [];
    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
    public TimeSpan Stall { get; set; } = TimeSpan.Zero;

    public LoopbackDevice(params Func<string, byte[]?>[] replies)
    {
        foreach (var r in replies) _replies.Enqueue(r);
        _listener.Start();
        _loop = Task.Run(Serve);
    }

    async Task Serve()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient c;
            try { c = await _listener.AcceptTcpClientAsync(_stop.Token); } catch { return; }
            using (c)
            {
                var s = c.GetStream();
                var buf = new byte[65536];
                var got = new MemoryStream();
                // Read the head, then any body announced by Content-Length.
                while (true)
                {
                    var n = await s.ReadAsync(buf);
                    if (n == 0) break;
                    got.Write(buf, 0, n);
                    var text = Encoding.UTF8.GetString(got.ToArray());
                    var end = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                    if (end < 0) continue;
                    var m = System.Text.RegularExpressions.Regex.Match(text, @"Content-Length: (\d+)");
                    var want = m.Success ? int.Parse(m.Groups[1].Value) : 0;
                    if (got.Length >= end + 4 + want) break;
                }
                var req = Encoding.UTF8.GetString(got.ToArray());
                lock (Requests) Requests.Add(req);
                var reply = _replies.Count > 0 ? _replies.Dequeue() : (_ => null);
                if (Stall > TimeSpan.Zero) { try { await Task.Delay(Stall, _stop.Token); } catch { } }
                var bytes = reply(req);
                if (bytes is not null) { try { await s.WriteAsync(bytes); } catch { } }
            }
        }
    }

    public static Func<string, byte[]?> Ok(string body, bool chunked = false) => _ =>
    {
        if (!chunked) return Bytes.Of($"HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\n\r\n{body}");
        var mid = body.Length / 2;
        string Chunk(string s) => $"{Encoding.UTF8.GetByteCount(s):x}\r\n{s}\r\n";
        return Bytes.Of("HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n\r\n" + Chunk(body[..mid]) + Chunk(body[mid..]) + "0\r\n\r\n");
    };

    public static Func<string, byte[]?> Status(int code, string reason) => _ => Bytes.Of($"HTTP/1.1 {code} {reason}\r\n\r\n");
    public static Func<string, byte[]?> Hang => _ => null;

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Stop();
        try { _loop.Wait(2000); } catch { }
    }
}

public class DeviceClientWireTests
{
    [Fact]
    public async Task DownloadSendsHashLiterallyOverHttp10()
    {
        var text = Shared.FixtureText("GIBSON_BURST2_#1.txt");
        using var dev = new LoopbackDevice(LoopbackDevice.Ok(text, chunked: true));
        var client = new DeviceClient("127.0.0.1", dev.Port, retries: 0);
        var bytes = await client.DownloadAsync("GIBSON_BURST2_#1.txt");
        Assert.Equal(Bytes.Of(text), bytes);
        var req = Assert.Single(dev.Requests);
        Assert.StartsWith("GET /GIBSON_BURST2_#1.txt HTTP/1.0\r\n", req);
        Assert.Contains("Host: 127.0.0.1\r\n", req);
        Assert.Contains("Connection: close\r\n", req);
    }

    [Fact]
    public async Task ListParsesTheServerFilesPage()
    {
        var page = Shared.FixtureText("serverFiles.html");
        using var dev = new LoopbackDevice(LoopbackDevice.Ok(page));
        var client = new DeviceClient("127.0.0.1", dev.Port);
        var files = await client.ListAsync();
        Assert.Equal(ListingParser.Parse(page), files);
        Assert.StartsWith("GET /serverFiles HTTP/1.0\r\n", dev.Requests.Single());
    }

    [Fact]
    public async Task DownloadRetriesOnceThenSucceeds()
    {
        using var dev = new LoopbackDevice(LoopbackDevice.Status(500, "Busy"), LoopbackDevice.Ok("hello"));
        var client = new DeviceClient("127.0.0.1", dev.Port, retries: 1);
        Assert.Equal(Bytes.Of("hello"), await client.DownloadAsync("x.txt"));
        Assert.Equal(2, dev.Requests.Count);
    }

    [Fact]
    public async Task DownloadGivesUpAfterRetries()
    {
        using var dev = new LoopbackDevice(LoopbackDevice.Status(404, "Not Found"), LoopbackDevice.Status(404, "Not Found"));
        var client = new DeviceClient("127.0.0.1", dev.Port, retries: 1);
        var e = await Assert.ThrowsAsync<DeviceException>(() => client.DownloadAsync("x.txt"));
        Assert.True(e.SameAs(DeviceException.Http(404, "/x.txt")));
        Assert.Equal(2, dev.Requests.Count);
    }

    [Fact]
    public async Task EmptyBodyIsAnError()
    {
        using var dev = new LoopbackDevice(LoopbackDevice.Ok(""));
        var client = new DeviceClient("127.0.0.1", dev.Port, retries: 0);
        var e = await Assert.ThrowsAsync<DeviceException>(() => client.DownloadAsync("x.txt"));
        Assert.Equal(DeviceErrorKind.Empty, e.Kind);
    }

    [Fact]
    public async Task SilentDeviceTimesOut()
    {
        using var dev = new LoopbackDevice(LoopbackDevice.Hang) { Stall = TimeSpan.FromSeconds(5) };
        var client = new DeviceClient("127.0.0.1", dev.Port, listTimeout: 0.3);
        var e = await Assert.ThrowsAsync<DeviceException>(() => client.ListAsync());
        Assert.Equal(DeviceErrorKind.Timeout, e.Kind);
        Assert.Equal("Timed out (/serverFiles, 0 s)", e.Message);
    }

    [Fact]
    public async Task NothingListeningIsAConnectionError()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        var client = new DeviceClient("127.0.0.1", port);
        var e = await Assert.ThrowsAsync<DeviceException>(() => client.ListAsync());
        Assert.Equal(DeviceErrorKind.Connection, e.Kind);
        Assert.StartsWith("Device not reachable. ", Store.OfflineMessage(e));
    }

    [Fact]
    public async Task DeletePostsTheFormAndAcceptsARedirect()
    {
        using var dev = new LoopbackDevice(_ => Bytes.Of("HTTP/1.1 303 See Other\r\nLocation: /\r\n\r\n"));
        var client = new DeviceClient("127.0.0.1", dev.Port);
        await client.DeleteFileAsync("GIBSON_BURST2_#1.txt");
        var req = dev.Requests.Single();
        Assert.StartsWith("POST /delete HTTP/1.0\r\n", req);
        Assert.Contains("Content-Type: application/x-www-form-urlencoded\r\n", req);
        Assert.EndsWith("\r\n\r\ndelete=GIBSON_BURST2_%231.txt", req);
    }

    [Fact]
    public async Task DeleteRefusesPathsOutsideTheAllowList()
    {
        using var dev = new LoopbackDevice();
        var client = new DeviceClient("127.0.0.1", dev.Port);
        await Assert.ThrowsAsync<DeviceException>(() => client.DeleteFileAsync("../config.txt"));
        await Assert.ThrowsAsync<DeviceException>(() => client.DeleteFileAsync("a/b.txt"));
        Assert.Empty(dev.Requests);
    }

    [Fact]
    public async Task SyncAgainstTheLoopbackDevice()
    {
        using var root = new TempRoot();
        var names = new[] { "G_PAF.txt", "GIBSON_BURST2_#1.txt" };
        var page = string.Join("", names.Select(n => $"<a href='/{n}' download>{n}&nbsp&nbspSize bits = {Shared.FixtureBytes(n).Length}</a><br>"));
        var listed = ListingParser.Parse(page);
        Assert.Equal(names.Order(StringComparer.Ordinal), listed.Select(f => f.Name).Order(StringComparer.Ordinal));
        using var dev = new LoopbackDevice(
            [LoopbackDevice.Ok(page), .. listed.Select(f => LoopbackDevice.Ok(Shared.FixtureText(f.Name)))]);
        var store = new Store(root.Paths);
        var r = await store.SyncAsync(new DeviceClient("127.0.0.1", dev.Port));
        Assert.True(r.Ok, string.Join("; ", r.Errors));
        Assert.Equal("2 new, 0 unchanged", r.Message);
        Assert.Equal(["g-paf", "gibson-burst2-1"], store.LoadPickups().Pickups.Select(p => p.Id).Order(StringComparer.Ordinal));
    }
}

/// Port of responseCompleteAtContentLength (CoreTests.swift): a download finishes at Content-Length.
public class CompleteLengthTests
{
    static int? L(string s) => RawHttp.CompleteLength(Encoding.UTF8.GetBytes(s));

    [Fact]
    public void FinishesAtContentLength()
    {
        Assert.Null(L("HTTP/1.0 200 OK\r\nContent-Length: 5\r\n"));
        Assert.Equal(43, L("HTTP/1.0 200 OK\r\nContent-Length: 5\r\n\r\nab"));
        Assert.Equal(37, L("HTTP/1.0 200 OK\r\ncontent-length:0\r\n\r\n"));
        Assert.Null(L("HTTP/1.0 200 OK\r\nTransfer-Encoding: chunked\r\nContent-Length: 5\r\n\r\n"));
        Assert.Null(L("HTTP/1.0 200 OK\r\nServer: x\r\n\r\nabc"));
    }
}
