namespace Selvage.E2E.Tests;

/// <summary>The corrections of the editor in the real packages (issue 213).</summary>
[TestClass]
public sealed class CodeFixPackageTests
{
    // issue 213
    [TestMethod]
    [DataRow("Selvage.Build", """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup><ItemGroup><PackageReference Include="Selvage.Build" Version="VERSION" PrivateAssets="all" /></ItemGroup></Project>""")]
    [DataRow("Selvage.Sdk", """<Project Sdk="Selvage.Sdk/VERSION" />""")]
    public async Task FormatAddsTheAttributeAndTheBuildHasNoNewWarning(string package, string project)
    {
        var root = E2E.NewDirectory("fixes");
        var feed = Path.Combine(root, "feed");
        var directory = Path.Combine(root, "project");
        Directory.CreateDirectory(directory);
        // A cache of packages of its own: the version of a checkout is always the same one.
        var environment = new Dictionary<string, string?>
        {
            ["MSBUILDDISABLENODEREUSE"] = "1",
            ["NUGET_PACKAGES"] = Path.Combine(root, "cache"),
        };
        Task<ProcessResult> Dotnet(string workingDirectory, params string[] arguments)
            => Cli.InToolEnvironmentAsync(() => ProcessRunner.RunAsync("dotnet", arguments, workingDirectory, TimeSpan.FromMinutes(20), environment));

        var pack = await Cli.InToolEnvironmentAsync(() => ProcessRunner.RunAsync("dotnet", ["pack", "pack/" + package, "-c", "Release", "-o", feed, "-nologo", "-v:m"], E2E.RepoRoot, TimeSpan.FromMinutes(20),
            new Dictionary<string, string?> { ["MSBUILDDISABLENODEREUSE"] = "1" }));
        Assert.AreEqual(0, pack.ExitCode, pack.StandardOutput + pack.StandardError);
        // issue 563: an editor shows the descriptions of the contracts only if they lie beside the DLL under its name.
        using (var archive = System.IO.Compression.ZipFile.OpenRead(Directory.GetFiles(feed, "*.nupkg").Single()))
        {
            CollectionAssert.AreEquivalent(new[] { "contracts/Selvage.Contracts.dll", "contracts/Selvage.Contracts.xml" },
                archive.Entries.Select(e => e.FullName).Where(n => n.StartsWith("contracts/", StringComparison.Ordinal)).ToList());
        }

        var version = Path.GetFileNameWithoutExtension(Directory.GetFiles(feed, "*.nupkg").Single())[(package.Length + 1)..];
        File.WriteAllText(Path.Combine(root, "nuget.config"), $"""<configuration><packageSources><clear /><add key="local" value="{feed}" /></packageSources></configuration>""");
        File.WriteAllText(Path.Combine(directory, "Fixed.csproj"), project.Replace("VERSION", version, StringComparison.Ordinal));
        var code = Path.Combine(directory, "Code.cs");
        const string Before = "using Selvage;\n\npublic static class Code\n{\n    // Two clauses, one attribute.\n    public static int Same(int x)\n    {\n        Spec.Requires(x > 0);\n        Spec.Ensures((int r) => r == x);\n        return x;\n    }\n}\n";
        File.WriteAllText(code, Before);

        var format = await Dotnet(directory, "format", "analyzers", "Fixed.csproj", "--diagnostics", "SEL1013", "--severity", "error");
        Assert.AreEqual(0, format.ExitCode, format.StandardOutput + format.StandardError);
        Assert.AreEqual(Before.Replace("    public static int", "    [Verify]\n    public static int", StringComparison.Ordinal), File.ReadAllText(code).ReplaceLineEndings("\n"));

        // The compiler loads the DLL with the corrections next to the analyzer and must not say that it holds none (CS8033). The proofs of the build are the matter of other tests.
        var compile = await Dotnet(directory, "msbuild", "Fixed.csproj", "-t:Compile", "-p:Configuration=Release", "-warnaserror", "-nologo", "-v:m");
        Assert.AreEqual(0, compile.ExitCode, compile.StandardOutput + compile.StandardError);
        Assert.DoesNotContain("warning", compile.StandardOutput);
    }
}
