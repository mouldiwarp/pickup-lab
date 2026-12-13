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
