using System.IO.Compression;
using System.Xml.Linq;
using NuGet.Versioning;

const string main = "HKW.SourceGeneratorUtils";
const string testing = main + ".Testing";
var expected = NuGetVersion.Parse(args[1]);
var repoRoot = args[2];
if (args.Length > 3)
{
    var tag = args[3];
    if (tag.StartsWith('v') is false || NuGetVersion.Parse(tag[1..]) != expected)
        throw new InvalidDataException($"Tag '{tag}' does not match v{expected}.");
}

var missing = new HashSet<string> { main, testing };
foreach (var path in Directory.EnumerateFiles(args[0], "*.nupkg"))
{
    using var archive = ZipFile.OpenRead(path);
    using var stream = archive
        .Entries.Single(e => e.FullName.EndsWith(".nuspec", StringComparison.OrdinalIgnoreCase))
        .Open();
    var root = XElement.Load(stream);
    var ns = root.Name.Namespace;
    var metadata = root.Element(ns + "metadata") ?? throw new InvalidDataException(path);
    var id = (string?)metadata.Element(ns + "id");
    var version = (string?)metadata.Element(ns + "version");
    if (id is null || missing.Remove(id) is false || NuGetVersion.Parse(version ?? "") != expected)
        throw new InvalidDataException(
            $"Unexpected package '{id}' version '{version}' in {path}. Expected {main} and {testing} at {expected}."
        );

    if (id == testing)
    {
        var dependencies = metadata
            .Element(ns + "dependencies")
            ?.Descendants(ns + "dependency")
            .Where(d => (string?)d.Attribute("id") == main)
            .ToArray();
        if (
            dependencies is not { Length: 1 }
            || VersionRange.TryParse(
                (string?)dependencies[0].Attribute("version") ?? "",
                out var range
            )
                is false
            || range.IsFloating
            || range.MinVersion != expected
            || range.Satisfies(expected) is false
        )
            throw new InvalidDataException(
                $"{testing} must depend on {main} starting at {expected} inclusive."
            );
    }
    VerifySources(Path.Combine(repoRoot, id), id, archive, metadata);
    Console.WriteLine($"Verified {id} {expected.ToNormalizedString()}");
}
if (missing.Count > 0)
    throw new InvalidDataException($"Missing packages: {string.Join(", ", missing)}.");

static void VerifySources(string project, string id, ZipArchive archive, XElement metadata)
{
    var expected = Directory
        .EnumerateFiles(project, "*.cs", SearchOption.AllDirectories)
        .Select(file => Path.GetRelativePath(project, file).Replace('\\', '/'))
        .Where(path => HasBuildDirectory(path) is false)
        .Select(path => $"contentFiles/cs/any/{id}/{path}")
        .ToHashSet(StringComparer.Ordinal);
    if (expected.Count == 0)
        throw new InvalidDataException($"No project sources found in {project}.");

    var missingEntries = new HashSet<string>(expected, StringComparer.Ordinal);
    foreach (var entry in archive.Entries)
    {
        var path = entry.FullName.Replace('\\', '/');
        if (HasBuildDirectory(path) || path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Unexpected build artifact in {id}: {path}.");
        if (
            path.EndsWith('/') is false
            && (
                path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                || path.StartsWith("contentFiles/", StringComparison.OrdinalIgnoreCase)
            )
            && missingEntries.Remove(path) is false
        )
            throw new InvalidDataException($"Unexpected or duplicate source in {id}: {path}.");
    }
    if (missingEntries.Count > 0)
        throw new InvalidDataException(
            $"Missing sources in {id}: {string.Join(", ", missingEntries)}."
        );

    var ns = metadata.Name.Namespace;
    foreach (var file in metadata.Elements(ns + "contentFiles").Elements(ns + "files"))
    {
        var include = ((string?)file.Attribute("include"))?.Replace('\\', '/');
        if (
            (string?)file.Attribute("buildAction") != "Compile"
            || file.Attribute("exclude") is not null
            || expected.Remove($"contentFiles/{include}") is false
        )
            throw new InvalidDataException(
                $"Invalid or duplicate contentFiles rule in {id}: {file}."
            );
    }
    if (expected.Count > 0)
        throw new InvalidDataException(
            $"Missing Compile rules in {id}: {string.Join(", ", expected)}."
        );
}

static bool HasBuildDirectory(string path) =>
    path.Split('/')
        .Any(part =>
            part.Equals("obj", StringComparison.OrdinalIgnoreCase)
            || part.Equals("bin", StringComparison.OrdinalIgnoreCase)
        );
