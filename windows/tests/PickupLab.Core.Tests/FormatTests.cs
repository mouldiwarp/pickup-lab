using System.Text.Json.Nodes;
using Xunit;

namespace PickupLab.Core.Tests;

/// The data folder is the contract between the Mac and Windows apps: these check C# reads and writes it the same way.
public class FormatTests
{
    [Fact]
    public void OptionDefaultsMatchGolden()
    {
        var g = Shared.GoldenNode("options.json").AsObject();
        Shared.AssertJsonEqual(g["defaults"], Shared.ToNode(Options.Defaults), "defaults");
        var free = new JsonArray(Options.FreeFields.Select(f => (JsonNode)new JsonObject
            { ["id"] = f.Id, ["label"] = f.Label, ["deviceKey"] = f.DeviceKey }).ToArray());
        Shared.AssertJsonEqual(g["freeFields"], free, "freeFields");
        Shared.AssertJsonEqual(g["hiddenFieldIds"], Shared.ToNode(Options.HiddenFieldIds.Order(StringComparer.Ordinal).ToList()), "hiddenFieldIds");
    }

    static string Sample(params string[] parts) => Path.Combine([Shared.LibrarySample, .. parts]);

    /// Reads each db/config file into the C# model, writes it back, and checks nothing was lost or changed.
    [Theory]
    [InlineData("db/captures.json", typeof(CapturesDb))]
    [InlineData("db/pickups.json", typeof(PickupsDb))]
    [InlineData("db/sync-log.json", typeof(List<SyncLogEntry>))]
    [InlineData("db/updates.json", typeof(UpdatesDb))]
    [InlineData("config/options.json", typeof(OptionsConfig))]
    public void LibrarySampleRoundTrips(string file, Type type)
    {
        var text = File.ReadAllText(Sample(file.Split('/')));
        var model = System.Text.Json.JsonSerializer.Deserialize(text, type, JsonFile.Options);
        Assert.NotNull(model);
        var written = JsonFile.Serialize(model);
        Shared.AssertJsonEqual(JsonNode.Parse(text), JsonNode.Parse(written), file);
    }

    [Fact]
    public void WriteIsSortedPrettyAndAtomic()
    {
        var dir = Directory.CreateTempSubdirectory("pickuplab-test");
        try
        {
            var path = Path.Combine(dir.FullName, "sub", "pickups.json");
            var p = new Pickup { Id = "a", Name = "Ünï / “quoted”", Construction = { ["zeta"] = "1", ["alpha"] = "2" } };
            JsonFile.Write(new PickupsDb { Pickups = [p] }, path);
            var text = File.ReadAllText(path);
            Assert.Contains("Ünï / “quoted”", text); // no \u escapes, no escaped slash
            Assert.True(text.IndexOf("\"alpha\"", StringComparison.Ordinal) < text.IndexOf("\"zeta\"", StringComparison.Ordinal));
            Assert.True(text.IndexOf("\"captureIds\"", StringComparison.Ordinal) < text.IndexOf("\"construction\"", StringComparison.Ordinal));
            Assert.DoesNotContain("\"status\"", text); // nil optionals are omitted, as in Swift
            Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!)); // no temp file left behind
            var back = JsonFile.Read<PickupsDb>(path)!;
            Assert.Equal("2", back.Pickups[0].Construction["alpha"]);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void PickupStatusUsesSwiftRawValues()
    {
        var text = JsonFile.Serialize(new Pickup { Status = PickupStatus.Archived });
        Assert.Contains("\"status\": \"archived\"", text);
        Assert.Equal(PickupStatus.Hidden, JsonFile.Deserialize<Pickup>("{\"status\":\"hidden\"}")!.Status);
    }

    [Fact]
    public void ConfigDecodesTolerantly()
    {
        var cfg = AppConfig.Decode("""{"deviceHost":"10.0.0.5","devicePort":"not a number","paper":"letter","newField":1,"load":{"cablePf":300,"volumeKohm":250,"toneKohm":250,"toneCapNf":47,"ampInputKohm":1000}}""");
        Assert.Equal("10.0.0.5", cfg.DeviceHost);
        Assert.Equal(80, cfg.DevicePort); // bad value keeps the default
        Assert.Equal(Paper.Letter, cfg.Paper);
        Assert.Equal(300, cfg.Load.CablePf);
        Assert.Equal(20, cfg.BackupsToKeep);
        Assert.Equal(AppConfig.DefaultDataRoot, AppConfig.Decode("not json").DataRoot);
        Assert.Equal("http://10.0.0.5", cfg.DeviceBaseDescription);
    }

    [Fact]
    public void RawFileMapsForwardSlashPaths()
    {
        var paths = new DataPaths(Path.Combine(Path.GetTempPath(), "lib"));
        var f = paths.RawFile("raw/2026-12-01/GIBSON_BURST2_#1__a2f869ca.txt");
        Assert.Equal(Path.Combine(paths.Raw, "2026-12-01", "GIBSON_BURST2_#1__a2f869ca.txt"), f);
    }
}

/// Raw copies keep the Tonefinder's file name, in a folder for the day they were measured (UAT feedback: no hash suffix).
public class RawFileNameTests
{
    [Fact]
    public void RawCopiesKeepTheDeviceName()
    {
        using var root = new TempRoot();
        var paths = root.Paths;
        var caps = new CapturesDb();
        var picks = new PickupsDb();
        var a = Shared.FixtureBytes("G_PAF.txt");
        var cap = Sync.ImportBytes(a, "G_PAF.txt", 1, caps, picks, paths, new InGuitarRule());
        Assert.NotNull(cap);
        var day = cap!.RawPath.Split('/')[1];
        Assert.Equal($"raw/{day}/G_PAF.txt", cap.RawPath);

        // A changed file with the same name, measured the same day, sits beside it as " (2)"; the first is untouched.
        var b = Shared.FixtureBytes("PAF_BRIDGE.txt");
        var path2 = Sync.SaveRaw(b, Sync.Sha256(b), "G_PAF", day, paths);
        Assert.Equal($"raw/{day}/G_PAF (2).txt", path2);
        Assert.Equal(a, File.ReadAllBytes(paths.RawFile(cap.RawPath)));
        // The same bytes again reuse their copy.
        Assert.Equal(path2, Sync.SaveRaw(b, Sync.Sha256(b), "G_PAF", day, paths));
    }

    /// A library from before 0.4.0: its raw files are renamed, the library follows, and it still reads.
    [Fact]
    public void OlderRawNamesAreTidied()
    {
        using var root = new TempRoot();
        var paths = root.Paths;
        var caps = new CapturesDb();
        var picks = new PickupsDb();
        // Two versions of G_PAF measured the same day and an unreferenced old copy, all under the old names.
        var a = Shared.FixtureBytes("G_PAF.txt");
        var b = Shared.FixtureBytes("PAF_BRIDGE.txt");
        var dir = Path.Combine(paths.Raw, "2026-12-01");
        Directory.CreateDirectory(dir);
        var i = 0;
        foreach (var bytes in new[] { a, b })
        {
            var name = $"G_PAF__{Sync.Sha256(bytes)[..8]}.txt";
            File.WriteAllBytes(Path.Combine(dir, name), bytes);
            File.SetLastWriteTimeUtc(Path.Combine(dir, name), new DateTime(2026, 1, 1, 0, 0, i++, DateTimeKind.Utc));
            Sync.ImportBytes(bytes, "G_PAF.txt", 1, caps, picks, paths, new InGuitarRule(), existingRawPath: $"raw/2026-12-01/{name}");
        }
        File.WriteAllText(Path.Combine(dir, "OLD__0123abcd.txt"), "orphan");
        var store = new Store(paths);
        store.SaveCaptures(caps);
        store.SavePickups(picks);

        Assert.Equal(3, store.TidyRawNames());
        var after = store.LoadCaptures().Captures.OrderBy(c => c.Version).ToList();
        Assert.Equal(["raw/2026-12-01/G_PAF.txt", "raw/2026-12-01/G_PAF (2).txt"], after.Select(c => c.RawPath));
        Assert.Equal(a, File.ReadAllBytes(paths.RawFile(after[0].RawPath)));
        Assert.Equal(b, File.ReadAllBytes(paths.RawFile(after[1].RawPath)));
        Assert.Equal(["G_PAF (2).txt", "G_PAF.txt", "OLD.txt"], Directory.GetFiles(dir).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal(0, store.TidyRawNames());
        // Rebuilding from raw keeps the device file names.
        store.ReimportFromRaw(new InGuitarRule());
        Assert.All(store.LoadCaptures().Captures, c => Assert.Equal("G_PAF.txt", c.FileName));
    }

    [Theory]
    [InlineData("G_PAF.txt", "G_PAF.txt")]
    [InlineData("G_PAF (2).txt", "G_PAF.txt")]
    [InlineData("GIBSON_BURST2_#1__a2f869ca.txt", "GIBSON_BURST2_#1.txt")]
    public void DeviceNameFromRawName(string raw, string device) => Assert.Equal(device, Sync.DeviceFileName(raw));
}
