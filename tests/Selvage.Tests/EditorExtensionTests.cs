using System.Text.RegularExpressions;

namespace Selvage.Tests;

/// <summary>The extensions for the editors are built without the solution, so nothing else notices a version that was left behind (issue 379).</summary>
[TestClass]
public sealed class EditorExtensionTests
{
    // issue 379
    [TestMethod]
    [DataRow("editors/vscode/package.json", "^  \"version\": \"([^\"]+)\"")]
    [DataRow("editors/vscode/package-lock.json", "^      \"version\": \"([^\"]+)\"")]
    [DataRow("editors/rider/build.gradle.kts", "^version = \"([^\"]+)\"")]
    [DataRow("editors/rider/test/build.gradle.kts", @"selvage-rider-([\d.]+)\.zip")]
    [DataRow("editors/visualstudio/Selvage.VisualStudio.csproj", "<Version>([^<]+)</Version>")]
    public void EveryExtensionHasTheVersionOfTheCheckout(string file, string pattern)
    {
        string Text(string name) => File.ReadAllText(Path.Combine(DiagnosticInventoryTests.Root, name));
        // The stores take no suffix, so an extension of 1.2.0-dev or 1.2.0-rc.1 is one of 1.2.0.
        var version = Regex.Match(Text("Directory.Build.props"), @"<Version>(\d+\.\d+\.\d+)[^<]*</Version>").Groups[1].Value;
        Assert.AreNotEqual("", version);
        Assert.AreEqual(version, Regex.Match(Text(file), pattern, RegexOptions.Multiline).Groups[1].Value);
    }

    /// <summary>The Marketplace takes a name only once, whoever publishes it, and "selvage" belongs to another product: the release of 1.5.0 was refused there.</summary>
    [TestMethod]
    public void TheExtensionForVsCodeHasANameOfItsOwnEverywhere()
    {
        string Text(string name) => File.ReadAllText(Path.Combine(DiagnosticInventoryTests.Root, name));
        string Field(string name) => Regex.Match(Text("editors/vscode/package.json"), $"^  \"{name}\": \"([^\"]+)\"", RegexOptions.Multiline).Groups[1].Value;

        var name = Field("name");
        Assert.AreNotEqual("", name);
        Assert.AreNotEqual("selvage", name);
        foreach (Match named in Regex.Matches(Text("editors/vscode/package-lock.json").Split("\"node_modules/")[0], "^ +\"name\": \"([^\"]+)\"", RegexOptions.Multiline))
        {
            Assert.AreEqual(name, named.Groups[1].Value);
        }

        foreach (var test in new[] { "suite.js", "thread.js", "journey-suite.js" })
        {
            Assert.AreEqual($"{Field("publisher")}.{name}", Regex.Match(Text($"editors/vscode/test/{test}"), "getExtension\\(\"([^\"]+)\"\\)").Groups[1].Value, test);
        }
    }
}
