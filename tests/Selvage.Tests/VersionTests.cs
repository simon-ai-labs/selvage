using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Selvage.Tests;

/// <summary>
/// A package made from this checkout has a version number of its own. NuGet keeps one package for each number, so one that is
/// published already would be mixed up with the package from nuget.org.
/// </summary>
[TestClass]
public sealed class VersionTests
{
    private static string Version { get; } = XDocument.Load(Path.Combine(Repo.Root, "Directory.Build.props")).Descendants("Version").Single().Value;

    [TestMethod]
    public void ThisCheckoutHasAnotherVersionThanTheReleaseThatVerifiesIt()
    {
        var published = XDocument.Load(Path.Combine(Repo.Root, "Directory.Packages.props")).Descendants("PackageVersion")
            .Single(p => p.Attribute("Include")!.Value == "Selvage.Build").Attribute("Version")!.Value;

        Assert.AreNotEqual(published, Version);
    }

    [TestMethod]
    public void TemplateAndSamplesNameTheVersionOfThisCheckout()
    {
        var template = XDocument.Load(Path.Combine(Repo.Root, "pack", "Selvage.Templates", "content", "selvage-lib", "SelvageLib.csproj"));
        Assert.AreEqual(Version, template.Descendants("PackageReference").Single(p => p.Attribute("Include")!.Value == "Selvage.Build").Attribute("Version")!.Value);

        var samples = Directory.GetFiles(Path.Combine(Repo.Root, "samples"), "global.json", SearchOption.AllDirectories);
        Assert.IsNotEmpty(samples);
        foreach (var sample in samples)
        {
            Assert.AreEqual(Version, JsonNode.Parse(File.ReadAllText(sample))!["msbuild-sdks"]!["Selvage.Sdk"]!.GetValue<string>(), sample);
        }
    }

    /// <summary>
    /// issue 519: a new SDK that the lock does not admit must not reach a build by itself. A global.json names the lowest SDK of the lock, as a user has it.
    /// The Dockerfiles and the workflows name the one that Selvage is built with (eng/build-sdk.json), or the feature band where the packages are tried.
    /// </summary>
    [TestMethod]
    public void EveryPlaceNamesAnSdkThatTheLockAdmits()
    {
        Assert.IsTrue(Lock(Repo.Root).Accepts(BuildSdk(Repo.Root)), BuildSdk(Repo.Root));
        CollectionAssert.AreEqual(Array.Empty<string>(), OtherSdks(Repo.Root).ToArray(), string.Join(Environment.NewLine, OtherSdks(Repo.Root)));
    }

    // issue 519
    [TestMethod]
    public void EveryGlobalJsonStaysInTheFeatureBand()
    {
        var others = GlobalJsons(Repo.Root).Where(f => Sdk(f)["rollForward"]?.GetValue<string>() != "latestPatch").Select(f => Path.GetRelativePath(Repo.Root, f)).ToArray();
        Assert.IsEmpty(others, string.Join(", ", others));
    }

    // issue 519
    [TestMethod]
    [DataRow("eng/docker/Dockerfile.build", "ARG DOTNET_SDK=11.0.101", "ARG DOTNET_SDK=11.0.100", true, DisplayName = "one container with another patch")]
    [DataRow("eng/docker/Dockerfile.verifier", "ARG DOTNET_SDK=11.0.101", "ARG DOTNET_SDK=11.0.200", true, DisplayName = "the other container with another feature band")]
    [DataRow("global.json", "\"version\": \"11.0.100\"", "\"version\": \"11.0.101\"", true, DisplayName = "a global.json that refuses the lowest SDK of the lock")]
    [DataRow("samples/Payments/global.json", "\"version\": \"11.0.100\"", "\"version\": \"12.0.100\"", true, DisplayName = "a sample")]
    [DataRow("pack/Selvage.Templates/content/selvage-lib/global.json", "\"version\": \"11.0.100\"", "\"version\": \"11.0.200\"", true, DisplayName = "the template")]
    [DataRow(".github/workflows/publish.yml", "dotnet-version: 11.0.101", "dotnet-version: 11.0.x", true, DisplayName = "a workflow with the newest SDK")]
    [DataRow(".github/workflows/publish.yml", "dotnet-version: 11.0.101", "dotnet-version: 11.0.1xx", false, DisplayName = "neighbour: the newest patch of the band")]
    public void AnotherSdkIsNoticed(string file, string here, string changed, bool noticed)
    {
        using var copy = new TempDirectory();
        foreach (var source in GlobalJsons(Repo.Root).Concat(Dockerfiles(Repo.Root)).Concat(Workflows(Repo.Root)).Append(LockFile(Repo.Root)).Append(BuildSdkFile(Repo.Root)))
        {
            var target = Path.Combine(copy.Path, Path.GetRelativePath(Repo.Root, source));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(source, target);
        }

        CollectionAssert.AreEqual(Array.Empty<string>(), OtherSdks(copy.Path).ToArray());

        var path = Path.Combine(copy.Path, file);
        // nosemgrep: csharp.lang.security.filesystem.unsafe-path-combine.unsafe-path-combine - one of the files that the rows above name, in a copy
        var text = File.ReadAllText(path);
        StringAssert.Contains(text, here);
        // nosemgrep: csharp.lang.security.filesystem.unsafe-path-combine.unsafe-path-combine - as above
        File.WriteAllText(path, text.Replace(here, changed));

        Assert.AreEqual(noticed ? 1 : 0, OtherSdks(copy.Path).Count(o => o.StartsWith(file + ":", StringComparison.Ordinal)));
    }

    /// <summary>The places below <paramref name="root"/> that name another SDK than the one that belongs there.</summary>
    private static IEnumerable<string> OtherSdks(string root)
    {
        var lowest = Lock(root).Version;
        var build = BuildSdk(root);
        var band = lowest[..^2] + "xx";
        // In the action the version comes from eng/build-sdk.json; eng/ci/test_toolchain.py runs the step that reads it.
        string[] inWorkflows = [build, band, "${{ steps.sdk.outputs.version }}"];
        return GlobalJsons(root).Select(f => (File: f, Version: Sdk(f)["version"]!.GetValue<string>())).Where(p => p.Version != lowest)
            .Concat(Dockerfiles(root).SelectMany(f => Named(f, @"DOTNET_SDK=(\S+)")).Where(p => p.Version != build))
            .Concat(Workflows(root).SelectMany(f => Named(f, @"dotnet-version:[ ]*(.+?)[ ]*$")).Where(p => !inWorkflows.Contains(p.Version)))
            .Select(p => $"{Path.GetRelativePath(root, p.File).Replace('\\', '/')}: {p.Version}");

        static IEnumerable<(string File, string Version)> Named(string file, string pattern)
            => Regex.Matches(File.ReadAllText(file).ReplaceLineEndings("\n"), pattern, RegexOptions.Multiline).Select(m => (file, m.Groups[1].Value));
    }

    private static string LockFile(string root) => Path.Combine(root, "eng", "toolchain.lock.json");

    private static string BuildSdkFile(string root) => Path.Combine(root, "eng", "build-sdk.json");

    private static LockedSdk Lock(string root) => EvidenceJson.Read<ToolchainLock>(File.ReadAllText(LockFile(root))).VerifierSdk;

    private static string BuildSdk(string root) => JsonNode.Parse(File.ReadAllText(BuildSdkFile(root)))!["version"]!.GetValue<string>();

    private static JsonNode Sdk(string globalJson) => JsonNode.Parse(File.ReadAllText(globalJson))!["sdk"]!;

    private static string[] GlobalJsons(string root)
        => [Path.Combine(root, "global.json"), .. new[] { "samples", "pack" }.SelectMany(d => Directory.GetFiles(Path.Combine(root, d), "global.json", SearchOption.AllDirectories))];

    private static string[] Dockerfiles(string root) => Directory.GetFiles(Path.Combine(root, "eng", "docker"), "Dockerfile.*");

    private static string[] Workflows(string root) => Directory.GetFiles(Path.Combine(root, ".github"), "*.yml", SearchOption.AllDirectories);
}
