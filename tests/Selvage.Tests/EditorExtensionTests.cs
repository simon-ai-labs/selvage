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
}
