using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Xunit;

namespace PickupLab.Core.Tests;

// FirmwareUpdateTests.swift
public class FirmwareUpdateTests
{
    static readonly byte[] Bytes = Enumerable.Range(0, 60_000).Select(i => unchecked((byte)(i * 31 + i / 251))).ToArray();
    static FirmwareImage Image() => new(Bytes, Bytes.Length, Convert.ToHexStringLower(SHA256.HashData(Bytes)));

    [Fact]
    public void OnlyTheExpectedFileIsAnImage()
    {
        Assert.All([[], Bytes, new byte[Firmware.Size]], (byte[] b) => Assert.Throws<FirmwareUpdateException>(() => new FirmwareImage(b)));
        var changed = (byte[])Bytes.Clone();
        changed[30_000] ^= 1;
        Assert.Throws<FirmwareUpdateException>(() => new FirmwareImage(changed, changed.Length, Convert.ToHexStringLower(SHA256.HashData(Bytes))));
    }

    [Fact]
    public void OnlyKnownSoftwareIsUpdated()
    {
        static bool Ok(string v, string r = "app1", string b = "app1") => new DeviceSoftware(v, r, b).CanBeUpdated;
        Assert.True(Ok("TF_42") && Ok("TF_43_DIRECT_CONTROL_3_0_1", "app0", "app0"));
        Assert.False(Ok("TF_41") || Ok("") || Ok("TF_43_DIRECT_CONTROL_3_0_2") || Ok("TF_42", "app0", "app1") || Ok("TF_42", "factory", "factory"));
        Assert.Equal(new DeviceSoftware("TF_42", "app1", "app0"), DeviceSoftware.Read("""{"version":"TF_42","heap":1,"running":"app1","boot":"app0","reset":1}"""u8.ToArray()));
        Assert.Null(DeviceSoftware.Read("<html>"u8.ToArray()));
        Assert.Null(DeviceSoftware.Read("""{"version":"TF_42"}"""u8.ToArray()));
    }

    [Fact]
    public void FormIsWhatABrowserSends()
    {
        var text = Encoding.ASCII.GetString(FirmwareUpdater.Request("h", "IMAGE"u8, "B"));
        var parts = text.Split("\r\n\r\n");
        Assert.StartsWith("POST /update HTTP/1.1\r\nHost: h\r\n", parts[0]);
        Assert.Contains("Content-Type: multipart/form-data; boundary=B\r\n", parts[0]);
        Assert.Equal($"--B\r\nContent-Disposition: form-data; name=\"file\"; filename=\"{Firmware.FileName}\"\r\nContent-Type: application/octet-stream", parts[1]);
        Assert.Equal("IMAGE\r\n--B--\r\n", parts[2]);
        Assert.Contains($"Content-Length: {text.Length - parts[0].Length - 4}\r\n", parts[0]);
    }

    [Theory]
    [InlineData("HTTP/1.1 200 OK\r\nA: b\r\n\r\nOK: image verified and selected. Rebooting.", FirmwareReplyKind.Accepted, "")]
    [InlineData("HTTP/1.1 500 Internal Server Error\r\n\r\nDevice busy", FirmwareReplyKind.Refused, "Device busy")]
    [InlineData("HTTP/1.1 200 OK\r\n\r\nUPLOAD OK", FirmwareReplyKind.Refused, "UPLOAD OK")]
    [InlineData("HTTP/1.1 404 Not Found\r\n\r\n<html>x</html>", FirmwareReplyKind.Refused, "HTTP 404")]
    [InlineData("HTTP/1.1 200 OK", FirmwareReplyKind.NoAnswer, "")]
    public void Replies(string raw, FirmwareReplyKind kind, string reason) => Assert.Equal(new FirmwareReply(kind, reason), FirmwareUpdater.Reply(Encoding.UTF8.GetBytes(raw)));

    /// Takes one connection, reads `take` bytes (the whole request when null), answers and closes.
    static async Task<(FirmwareReply? Reply, Exception? Error, byte[] Got)> Send(string answer, int? take = null)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var server = Task.Run(async () =>
        {
            using var c = await listener.AcceptTcpClientAsync();
            var got = new MemoryStream();
            var chunk = new byte[4096];
            while (got.Length < (take ?? int.MaxValue) && !(RawHttp.CompleteLength(got.ToArray()) is { } n && got.Length >= n))
            {
                var r = await c.GetStream().ReadAsync(chunk);
                if (r == 0) break;
                got.Write(chunk, 0, r);
            }
            if (take is not null) c.LingerState = new LingerOption(true, 0);
            if (answer != "") await c.GetStream().WriteAsync(Encoding.UTF8.GetBytes(answer));
            return got.ToArray();
        });
        var u = new FirmwareUpdater("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port);
        FirmwareReply? reply = null;
        Exception? error = null;
        try { reply = await u.SendAsync(Image(), _ => { }); }
        catch (Exception e) { error = e; }
        var all = await server;
        Assert.False(listener.Pending()); // never a second try
        listener.Stop();
        return (reply, error, all);
    }

    [Fact]
    public async Task SendsTheFileOnce()
    {
        var (reply, _, got) = await Send("HTTP/1.1 200 OK\r\nConnection: close\r\n\r\nOK: image verified and selected. Rebooting.");
        Assert.Equal(FirmwareReplyKind.Accepted, reply?.Kind);
        Assert.True(got.AsSpan().IndexOf(Bytes) > 0);
    }

    [Fact]
    public async Task ALostAnswerIsNotAFailure() => Assert.Equal(FirmwareReplyKind.NoAnswer, (await Send("")).Reply?.Kind);

    [Fact]
    public async Task NoConnectionSendsNothing() => await Assert.ThrowsAsync<DeviceException>(() => new FirmwareUpdater("127.0.0.1", 9).SendAsync(Image(), _ => { }));

    sealed class Fake : IFirmwareDevice
    {
        public DeviceSoftware Now = new("TF_42", "app1", "app1");
        public bool Free = true;
        public FirmwareReply Reply = new(FirmwareReplyKind.Accepted);
        public Queue<string?> States = new();
        public int Sends;
        public Task<DeviceSoftware> SoftwareAsync() => Task.FromResult(Now);
        public Task<bool> IsFreeAsync() => Task.FromResult(Free);
        public Task<FirmwareState> FirmwareAsync() => States.TryDequeue(out var s) && s is not null ? Task.FromResult(new FirmwareState(s)) : throw DeviceException.Timeout("x");
        public Task<FirmwareReply> SendAsync(FirmwareImage image, Action<double> progress) { Sends++; return Task.FromResult(Reply); }
    }
    static Task<FirmwareOutcome> Run(Fake d, Func<Task<FirmwareImage>>? image = null, int limitMs = 30_000) =>
        new FirmwareInstall(d, TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(limitMs)).RunAsync(image ?? (() => Task.FromResult(Image())), (_, _) => { });

    [Fact]
    public async Task Outcomes()
    {
        var d = new Fake { States = new([null, null, "3.0.2"]) };
        Assert.Equal(FirmwareOutcomeKind.Updated, (await Run(d)).Kind);
        (d.Reply, d.States) = (new(FirmwareReplyKind.NoAnswer), new([null, "3.0.2"]));
        Assert.Equal(FirmwareOutcomeKind.Updated, (await Run(d)).Kind);
        d.States = new([null, ""]);
        Assert.Equal(FirmwareOutcomeKind.Unchanged, (await Run(d)).Kind);
        Assert.Equal(FirmwareOutcomeKind.Silent, (await Run(d, limitMs: 100)).Kind);
        d.Reply = new(FirmwareReplyKind.Refused, "Device busy");
        Assert.Equal(new FirmwareOutcome(FirmwareOutcomeKind.Refused, "Device busy"), await Run(d));
        Assert.Equal(5, d.Sends);
    }

    [Fact]
    public async Task NothingIsSentUnlessAllIsWell()
    {
        var d = new Fake();
        await Assert.ThrowsAsync<FirmwareUpdateException>(() => Run(d, () => Task.FromResult(new FirmwareImage(Bytes))));
        d.Free = false;
        await Assert.ThrowsAsync<FirmwareUpdateException>(() => Run(d));
        (d.Free, d.Now) = (true, new("TF_99", "app1", "app1"));
        await Assert.ThrowsAsync<FirmwareUpdateException>(() => Run(d));
        Assert.Equal(0, d.Sends);
    }
}
