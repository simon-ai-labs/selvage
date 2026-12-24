using System.Text.Json.Nodes;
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
}
