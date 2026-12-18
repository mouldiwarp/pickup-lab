// HelpGen: builds the in-app help and the shared tooltip text. Run from the repo root:
//     dotnet run --project tools/HelpGen
// Inputs:  docs/*.md and CHANGELOG.md (listed in shared/help-source/topics.json),
//          shared/help-source/tooltips/*.json (flat "area.name": "text" objects).
// Outputs: shared/help/ (HTML pages, help.css, help.js, search-index.js, images/),
//          Sources/PickupLab/Generated/Help.swift and windows/src/PickupLab.App/Generated/Help.cs
//          (the Tips and HelpTopics constants). Output is deterministic; CI fails if it is out of date.
// "--check" makes no changes and exits 1 if anything would change.

using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Markdig;
using Markdig.Extensions.AutoIdentifiers;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

var check = args.Contains("--check");
var root = FindRoot();
var errors = new List<string>();
var written = new List<string>();
var changed = new List<string>();

var topicsDoc = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "shared/help-source/topics.json")));
var pages = topicsDoc.RootElement.GetProperty("pages").EnumerateArray()
    .Select(p => new Page(p.GetProperty("source").GetString()!, p.GetProperty("file").GetString()!, p.GetProperty("title").GetString()!))
    .ToList();
var onlineBase = topicsDoc.RootElement.GetProperty("online").GetProperty("base").GetString()!;
var topics = topicsDoc.RootElement.GetProperty("topics").EnumerateObject()
    .Select(p => (Key: p.Name, Target: p.Value.GetString()!)).ToList();

var pipeline = new MarkdownPipelineBuilder()
    .UsePipeTables()
    .UseEmphasisExtras()
    .UseAutoLinks()
    .UseAutoIdentifiers(AutoIdentifierOptions.GitHub)
    .Build();

var bySource = pages.ToDictionary(p => Norm(p.Source), p => p);
var outDir = Path.Combine(root, "shared/help");
var anchors = new Dictionary<string, HashSet<string>>(); // file -> ids
var links = new List<(string From, string File, string? Anchor)>();
var index = new List<SearchEntry>();
var bodies = new Dictionary<string, string>();

foreach (var page in pages)
{
    var srcPath = Path.Combine(root, page.Source);
    var md = File.ReadAllText(srcPath).Replace("\r\n", "\n");
    var doc = Markdown.Parse(md, pipeline);
    var srcDir = Path.GetDirectoryName(Norm(page.Source))!;

    foreach (var link in doc.Descendants<LinkInline>())
    {
        if (string.IsNullOrEmpty(link.Url)) continue;
        link.Url = RewriteUrl(link.Url, link.IsImage, srcDir, page);
    }

    var ids = new HashSet<string>();
    foreach (var h in doc.Descendants<HeadingBlock>())
        if (h.GetAttributes().Id is { } id) ids.Add(id);
    anchors[page.File] = ids;

    bodies[page.File] = Render(doc);
    index.AddRange(BuildIndex(doc, page));
}

// Validate internal links and topics.
foreach (var (from, file, anchor) in links)
{
    if (!anchors.TryGetValue(file, out var ids)) errors.Add($"{from}: link to unknown help page {file}");
    else if (anchor is not null && !ids.Contains(anchor)) errors.Add($"{from}: link to missing anchor {file}#{anchor}");
}
foreach (var (key, target) in topics)
{
    var (file, anchor) = Split(target);
    if (!anchors.TryGetValue(file, out var ids)) errors.Add($"topic {key}: unknown page {file}");
    else if (anchor is not null && !ids.Contains(anchor)) errors.Add($"topic {key}: missing anchor {target}");
}

// Tooltips.
var tips = new SortedDictionary<string, string>(StringComparer.Ordinal);
var tipDir = Path.Combine(root, "shared/help-source/tooltips");
foreach (var f in Directory.GetFiles(tipDir, "*.json").OrderBy(f => f, StringComparer.Ordinal))
{
    using var d = JsonDocument.Parse(File.ReadAllText(f));
    foreach (var p in d.RootElement.EnumerateObject())
    {
        if (!Regex.IsMatch(p.Name, "^[a-z][a-zA-Z0-9]*(\\.[a-z][a-zA-Z0-9]*)+$"))
            errors.Add($"{Path.GetFileName(f)}: bad tooltip key '{p.Name}' (use area.name, camelCase parts)");
        else if (!tips.TryAdd(p.Name, p.Value.GetString() ?? ""))
            errors.Add($"{Path.GetFileName(f)}: tooltip key '{p.Name}' is defined twice");
        else if (string.IsNullOrWhiteSpace(p.Value.GetString()))
            errors.Add($"{Path.GetFileName(f)}: tooltip '{p.Name}' is empty");
    }
}
var swiftNames = tips.Keys.GroupBy(SwiftName).Where(g => g.Count() > 1).Select(g => string.Join(", ", g));
foreach (var clash in swiftNames) errors.Add($"tooltip keys clash after joining: {clash}");

if (errors.Count > 0)
{
    foreach (var e in errors) Console.Error.WriteLine("error: " + e);
    return 1;
}

// Write the help site.
var expected = new HashSet<string>(StringComparer.Ordinal);
foreach (var page in pages)
    Emit(Path.Combine(outDir, page.File), PageHtml(page, bodies[page.File]));
Emit(Path.Combine(outDir, "help.css"), Asset("help.css"));
Emit(Path.Combine(outDir, "help.js"), Asset("help.js"));
Emit(Path.Combine(outDir, "search-index.js"),
    "// Generated by tools/HelpGen. Do not edit.\nwindow.HELP_INDEX = " +
    JsonSerializer.Serialize(index, new JsonSerializerOptions { WriteIndented = false, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) + ";\n");
var topicsOut = new SortedDictionary<string, string>(topics.ToDictionary(t => t.Key, t => t.Target), StringComparer.Ordinal);
Emit(Path.Combine(outDir, "topics.json"), JsonSerializer.Serialize(topicsOut, new JsonSerializerOptions { WriteIndented = true }) + "\n");
foreach (var img in Directory.GetFiles(Path.Combine(root, "docs/images")).OrderBy(f => f, StringComparer.Ordinal))
    EmitBytes(Path.Combine(outDir, "images", Path.GetFileName(img)), File.ReadAllBytes(img));

// Remove stale files from shared/help.
if (Directory.Exists(outDir))
    foreach (var f in Directory.GetFiles(outDir, "*", SearchOption.AllDirectories))
        if (!expected.Contains(Path.GetFullPath(f)))
        {
            changed.Add(Rel(f) + " (stale)");
            if (!check) File.Delete(f);
        }

// Generated constants for each app.
Emit(Path.Combine(root, "Sources/PickupLab/Generated/Help.swift"), SwiftFile());
Emit(Path.Combine(root, "windows/src/PickupLab.App/Generated/Help.cs"), CSharpFile());

// The built-in sample library: shared/sample-library/library.json lists the files in files/, which are embedded
// byte for byte (base64), so both apps give every sample the same capture id.
var samples = SampleEntries();
if (errors.Count > 0)
{
    foreach (var e in errors) Console.Error.WriteLine("error: " + e);
    return 1;
}
Emit(Path.Combine(root, "Sources/PickupLabCore/Generated/SampleLibraryData.swift"), SampleSwiftFile(samples));
Emit(Path.Combine(root, "windows/src/PickupLab.Core/Generated/SampleLibraryData.cs"), SampleCSharpFile(samples));

if (check)
{
    if (changed.Count == 0) { Console.WriteLine("Help and tooltips are up to date."); return 0; }
    Console.Error.WriteLine("Out of date (run: dotnet run --project tools/HelpGen):");
    foreach (var c in changed) Console.Error.WriteLine("  " + c);
    return 1;
}
Console.WriteLine(changed.Count == 0 ? "Nothing changed." : $"Updated {changed.Count} file(s):\n  " + string.Join("\n  ", changed));
return 0;

// ---------------------------------------------------------------------------------------------------------

string RewriteUrl(string url, bool isImage, string srcDir, Page page)
{
    if (Regex.IsMatch(url, "^[a-z][a-z0-9+.-]*:", RegexOptions.IgnoreCase)) return url; // http:, mailto:, …
    if (url.StartsWith('#'))
    {
        links.Add((page.Source, page.File, url[1..]));
        return url;
    }
    var hash = url.IndexOf('#');
    var path = hash < 0 ? url : url[..hash];
    var anchor = hash < 0 ? null : url[(hash + 1)..];
    var target = Norm(Path.Combine(srcDir, path));
    if (isImage || target.StartsWith("docs/images/"))
    {
        if (!target.StartsWith("docs/images/")) errors.Add($"{page.Source}: image outside docs/images: {url}");
        return "images/" + Path.GetFileName(target);
    }
    if (bySource.TryGetValue(target, out var p))
    {
        links.Add((page.Source, p.File, anchor));
        return p.File + (anchor is null ? "" : "#" + anchor);
    }
    if (!File.Exists(Path.Combine(root, target))) errors.Add($"{page.Source}: broken link {url}");
    return onlineBase + target + (anchor is null ? "" : "#" + anchor);
}

string Render(MarkdownDocument doc)
{
    using var sw = new StringWriter();
    var r = new HtmlRenderer(sw);
    pipeline.Setup(r);
    r.Render(doc);
    return sw.ToString().Replace("\r\n", "\n");
}

IEnumerable<SearchEntry> BuildIndex(MarkdownDocument doc, Page page)
{
    string? heading = page.Title, anchor = null;
    var text = new StringBuilder();
    var list = new List<SearchEntry>();
    void Flush()
    {
        var t = Regex.Replace(text.ToString(), "\\s+", " ").Trim();
        if (t.Length > 1500) t = t[..1500];
        if (heading is not null) list.Add(new SearchEntry(page.File + (anchor is null ? "" : "#" + anchor), page.Title, heading, t));
        text.Clear();
    }
    foreach (var block in doc)
    {
        if (block is HeadingBlock h && h.Level <= 3)
        {
            Flush();
            heading = PlainText(h.Inline);
            anchor = h.Level == 1 ? null : h.GetAttributes().Id;
            continue;
        }
        if (block is CodeBlock) continue; // circuit diagrams and file samples: noise in search
        text.Append(' ').Append(StripHtml(RenderBlock(block)));
    }
    Flush();
    return list;
}

string RenderBlock(Block block)
{
    using var sw = new StringWriter();
    var r = new HtmlRenderer(sw);
    pipeline.Setup(r);
    r.Render(block);
    return sw.ToString();
}

static string StripHtml(string html) => WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]+>", " "));

static string PlainText(ContainerInline? inline)
{
    if (inline is null) return "";
    var sb = new StringBuilder();
    foreach (var i in inline.Descendants<Inline>())
        switch (i)
        {
            case LiteralInline l: sb.Append(l.Content.ToString()); break;
            case CodeInline c: sb.Append(c.Content); break;
        }
    return sb.ToString().Trim();
}

string PageHtml(Page page, string body)
{
    var nav = new StringBuilder();
    foreach (var p in pages)
        nav.Append($"      <li><a href=\"{p.File}\"{(p == page ? " aria-current=\"page\"" : "")}>{WebUtility.HtmlEncode(p.Title)}</a></li>\n");
    return $$"""
        <!DOCTYPE html>
        <html lang="en">
        <head>
        <meta charset="utf-8">
        <meta name="viewport" content="width=device-width, initial-scale=1">
        <title>{{WebUtility.HtmlEncode(page.Title)}} · Pickup Lab Help</title>
        <!-- Generated by tools/HelpGen from {{page.Source}}. Edit the Markdown, not this file. -->
        <link rel="stylesheet" href="help.css">
        <script src="search-index.js" defer></script>
        <script src="help.js" defer></script>
        </head>
        <body>
        <nav class="side" aria-label="Help contents">
          <div class="brand">Pickup Lab Help</div>
          <input type="search" id="help-search" placeholder="Search help" aria-label="Search help" autocomplete="off">
          <ul class="toc">
        {{nav}}  </ul>
        </nav>
        <main>
          <section id="results" hidden aria-live="polite"></section>
          <article id="content">
        {{body}}  </article>
        </main>
        </body>
        </html>

        """;
}

string SwiftFile()
{
    var sb = new StringBuilder();
    sb.Append("// Generated by tools/HelpGen from shared/help-source. Do not edit: change the JSON and run\n");
    sb.Append("//     dotnet run --project tools/HelpGen\n\n");
    sb.Append("/// Tooltip text, shared word for word with the Windows app (Help.cs).\n");
    sb.Append("enum Tips {\n");
    foreach (var (k, v) in tips) sb.Append($"    /// `{k}`\n    static let {SwiftName(k)} = {SwiftString(v)}\n");
    sb.Append("}\n\n");
    sb.Append("/// Help pages (relative to the help folder) that the app can open.\n");
    sb.Append("enum HelpTopics {\n");
    foreach (var (k, v) in topicsOut) sb.Append($"    static let {k} = {SwiftString(v)}\n");
    sb.Append("\n    /// Topic for a sidebar section's ? button, by `Section.rawValue`.\n");
    sb.Append("    static let byKey: [String: String] = [\n");
    foreach (var (k, v) in topicsOut) sb.Append($"        {SwiftString(k)}: {SwiftString(v)},\n");
    sb.Append("    ]\n}\n");
    return sb.ToString();
}

string CSharpFile()
{
    var sb = new StringBuilder();
    sb.Append("// Generated by tools/HelpGen from shared/help-source. Do not edit: change the JSON and run\n");
    sb.Append("//     dotnet run --project tools/HelpGen\n\n");
    sb.Append("namespace PickupLab.App;\n\n");
    sb.Append("/// <summary>Tooltip text, shared word for word with the Mac app (Help.swift).\n");
    sb.Append("/// In XAML: ToolTip=\"{x:Static app:Tips.LibrarySearch}\".</summary>\n");
    sb.Append("public static class Tips\n{\n");
    foreach (var (k, v) in tips) sb.Append($"    /// <summary><c>{k}</c></summary>\n    public const string {CsName(k)} = {CsString(v)};\n");
    sb.Append("}\n\n");
    sb.Append("/// <summary>Help pages (relative to the help folder) that the app can open.</summary>\n");
    sb.Append("public static class HelpTopics\n{\n");
    foreach (var (k, v) in topicsOut) sb.Append($"    public const string {char.ToUpperInvariant(k[0]) + k[1..]} = {CsString(v)};\n");
    sb.Append("\n    /// <summary>Topic for a sidebar section's ? button, by the section's raw value.</summary>\n");
    sb.Append("    public static readonly IReadOnlyDictionary<string, string> ByKey = new Dictionary<string, string>\n    {\n");
    foreach (var (k, v) in topicsOut) sb.Append($"        [{CsString(k)}] = {CsString(v)},\n");
    sb.Append("    };\n}\n");
    return sb.ToString();
}

List<Sample> SampleEntries()
{
    var dir = Path.Combine(root, "shared/sample-library");
    var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "library.json")));
    var list = new List<Sample>();
    var ids = new HashSet<string>();
    foreach (var f in doc.RootElement.GetProperty("files").EnumerateArray())
    {
        var s = new Sample(f.GetProperty("id").GetString()!, f.GetProperty("file").GetString()!,
                           f.GetProperty("name").GetString()!, f.GetProperty("group").GetString()!, "", "");
        if (!Regex.IsMatch(s.Id, "^sample:[a-z0-9-]+$")) errors.Add($"sample library: bad id '{s.Id}'");
        if (!ids.Add(s.Id)) errors.Add($"sample library: id '{s.Id}' is used twice");
        var path = Path.Combine(dir, "files", s.File);
        if (!File.Exists(path)) { errors.Add($"sample library: missing file {s.File}"); continue; }
        var bytes = File.ReadAllBytes(path);
        var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));
        list.Add(s with { Sha256 = hash, Base64 = Convert.ToBase64String(bytes) });
    }
    var listed = list.Select(s => s.File).ToHashSet();
    foreach (var f in Directory.GetFiles(Path.Combine(dir, "files")).Select(Path.GetFileName).Order(StringComparer.Ordinal))
        if (!listed.Contains(f!)) errors.Add($"sample library: {f} is not listed in library.json");
    return list;
}

string SampleSwiftFile(List<Sample> samples)
{
    var sb = new StringBuilder();
    sb.Append("// Generated by tools/HelpGen from shared/sample-library. Do not edit: change the files and run\n");
    sb.Append("//     dotnet run --project tools/HelpGen\n\n");
    sb.Append("extension SampleLibrary {\n");
    sb.Append("    /// The original files, byte for byte (base64), with their SHA-256. Same list as SampleLibraryData.cs.\n");
    sb.Append("    static let entries: [Entry] = [\n");
    foreach (var s in samples)
        sb.Append($"        Entry(id: {SwiftString(s.Id)}, file: {SwiftString(s.File)}, name: {SwiftString(s.Name)}, group: {SwiftString(s.Group)},\n" +
                  $"              sha256: {SwiftString(s.Sha256)},\n              base64: {SwiftString(s.Base64)}),\n");
    sb.Append("    ]\n}\n");
    return sb.ToString();
}

string SampleCSharpFile(List<Sample> samples)
{
    var sb = new StringBuilder();
    sb.Append("// Generated by tools/HelpGen from shared/sample-library. Do not edit: change the files and run\n");
    sb.Append("//     dotnet run --project tools/HelpGen\n\n");
    sb.Append("namespace PickupLab.Core;\n\n");
    sb.Append("public static partial class SampleLibrary\n{\n");
    sb.Append("    /// <summary>The original files, byte for byte (base64), with their SHA-256. Same list as SampleLibraryData.swift.</summary>\n");
    sb.Append("    internal static readonly Entry[] Entries =\n    [\n");
    foreach (var s in samples)
        sb.Append($"        new({CsString(s.Id)}, {CsString(s.File)}, {CsString(s.Name)}, {CsString(s.Group)},\n" +
                  $"            {CsString(s.Sha256)},\n            {CsString(s.Base64)}),\n");
    sb.Append("    ];\n}\n");
    return sb.ToString();
}

static string SwiftName(string key)
{
    var parts = key.Split('.');
    return parts[0] + string.Concat(parts.Skip(1).Select(p => char.ToUpperInvariant(p[0]) + p[1..]));
}
static string CsName(string key) => string.Concat(key.Split('.').Select(p => char.ToUpperInvariant(p[0]) + p[1..]));

static string SwiftString(string s) =>
    "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n") + "\"";
static string CsString(string s) =>
    "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n") + "\"";

void Emit(string path, string text) => EmitBytes(path, new UTF8Encoding(false).GetBytes(text.Replace("\r\n", "\n")));

void EmitBytes(string path, byte[] bytes)
{
    var full = Path.GetFullPath(path);
    expected.Add(full);
    if (File.Exists(full) && Same(File.ReadAllBytes(full), bytes)) return;
    changed.Add(Rel(full));
    if (check) return;
    Directory.CreateDirectory(Path.GetDirectoryName(full)!);
    File.WriteAllBytes(full, bytes);
}

// Text files may come out of git with CRLF on Windows; compare those as LF.
static bool Same(byte[] existing, byte[] wanted)
{
    if (existing.AsSpan().SequenceEqual(wanted)) return true;
    if (Array.IndexOf(existing, (byte)0) >= 0) return false;
    return Encoding.UTF8.GetString(existing).Replace("\r\n", "\n") == Encoding.UTF8.GetString(wanted);
}

string Rel(string full) => Path.GetRelativePath(root, full).Replace('\\', '/');

static (string File, string? Anchor) Split(string target)
{
    var i = target.IndexOf('#');
    return i < 0 ? (target, null) : (target[..i], target[(i + 1)..]);
}

static string Norm(string p)
{
    var parts = new List<string>();
    foreach (var s in p.Replace('\\', '/').Split('/'))
    {
        if (s is "" or ".") continue;
        if (s == ".." && parts.Count > 0) parts.RemoveAt(parts.Count - 1);
        else parts.Add(s);
    }
    return string.Join('/', parts);
}

static string Asset(string name)
{
    using var s = typeof(Page).Assembly.GetManifestResourceStream("HelpGen.Assets." + name)
        ?? throw new InvalidOperationException("missing asset " + name);
    return new StreamReader(s).ReadToEnd();
}

static string FindRoot()
{
    var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
    while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Package.swift"))) dir = dir.Parent;
    return dir?.FullName ?? throw new InvalidOperationException("Run from inside the repo.");
}

record Page(string Source, string File, string Title);
record SearchEntry(string url, string page, string heading, string text);
record Sample(string Id, string File, string Name, string Group, string Sha256, string Base64);
