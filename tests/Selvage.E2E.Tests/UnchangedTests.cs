using Selvage.Cli.Live;

namespace Selvage.E2E.Tests;

/// <summary>
/// A build in which nothing changed does not start the verifier (issue 264, ADR-54). The measure is a log that the dotnet of these projects writes: it stands where
/// SelvageCommand looks for one, with a directory of runtimes beside it, and hands over to the real one.
/// </summary>
[TestClass]
public sealed class UnchangedTests
{
    private const string Source = """
        using Selvage;

        public static class Delivery
        {
            [Verify]
            public static int Same(int a)
            {
                Spec.Ensures((int r) => r == a);
                return RETURN;
            }
        }
        """;

    private static readonly string Good = Source.Replace("RETURN", "a", StringComparison.Ordinal);

    private sealed record Subject(Fixture Fixture, string Host, string Log)
    {
        public string Out => Path.Combine(BuildTests.OutDir(Fixture), "net11-release");

        public string Runtimes => Path.Combine(Host, "shared", "Microsoft.NETCore.App");

        /// <summary>Builds and says how often the tool was started.</summary>
        public async Task<(int Starts, ProcessResult Build)> BuildAsync(params string[] options)
        {
            var before = Lines();
            var build = await BuildTests.BuildAsync(Fixture, [.. options.Contains("Debug") ? Array.Empty<string>() : ["-c", "Release"], .. options]);
            return (Lines() - before, build);
        }

        public async Task AssertAsync(bool starts, string because, params string[] options)
        {
            var (count, build) = await BuildAsync(options);
            Assert.AreEqual(0, build.ExitCode, because + "\n" + build.StandardOutput);
            Assert.AreEqual(starts, count > 0, because + "\n" + build.StandardOutput);
            Assert.AreEqual(!starts, build.StandardOutput.Contains("Selvage: nothing changed since the last verification of Delivery.", StringComparison.Ordinal), build.StandardOutput);
            StringAssert.Contains(build.StandardOutput, "(Selvage: all rules proven");
        }

        private int Lines() => File.Exists(Log) ? File.ReadAllLines(Log).Length : 0;
    }

    /// <summary>The proof package is a copy without the compiled library: every proof of a build in these tests is kept or is one of the first build.</summary>
    private static Subject Create(string source)
    {
        var fixture = BuildTests.Create(source);
        var host = E2E.NewDirectory("host");
        var log = Path.Combine(host, "starts.log");
        var real = Path.GetFullPath(Path.Combine(System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", ".."));
        var runtimes = Path.Combine(host, "shared", "Microsoft.NETCore.App");
        foreach (var version in Directory.EnumerateDirectories(Path.Combine(real, "shared", "Microsoft.NETCore.App")))
        {
            var copy = Directory.CreateDirectory(Path.Combine(runtimes, Path.GetFileName(version))).FullName;
            foreach (var name in new[] { "System.Private.CoreLib.dll", "System.Linq.dll", "System.Runtime.Numerics.dll" })
            {
                File.Copy(Path.Combine(version, name), Path.Combine(copy, name));
            }
        }

        var tool = Path.Combine(host, "tools");
        E2E.CopyTree(AppContext.BaseDirectory, tool, _ => true);
        string dotnet;
        if (OperatingSystem.IsWindows())
        {
            dotnet = Path.Combine(host, "dotnet.cmd");
            File.WriteAllText(dotnet, $"@echo off\r\necho start>> \"{log}\"\r\n\"{Path.Combine(real, "dotnet.exe")}\" %*\r\n");
        }
        else
        {
            dotnet = Path.Combine(host, "dotnet");
            File.WriteAllText(dotnet, $"#!/bin/sh\necho start >> \"{log}\"\nexec \"{Path.Combine(real, "dotnet")}\" \"$@\"\n");
            File.SetUnixFileMode(dotnet, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        File.Copy(E2E.LockPath, Path.Combine(fixture.Directory, "lock.json"));
        BuildTests.AddProperties(fixture, $"""
            <SelvageCommand>"{dotnet}" exec --roll-forward LatestMajor "{Path.Combine(tool, "selvage.dll")}"</SelvageCommand>
            <SelvageLock>$(MSBuildProjectDirectory)/lock.json</SelvageLock>
            """);
        return new(fixture, host, log);
    }

    [TestMethod]
    public async Task SecondBuildStartsNoProcessOfSelvageAndEveryChangedInputDoes()
    {
        var subject = Create(Good);
        var directory = subject.Fixture.Directory;
        await subject.AssertAsync(true, "The first build.");
        await subject.AssertAsync(false, "Nothing changed.");
        await subject.AssertAsync(false, "And again.");

        async Task Changed(string what, Action change, params string[] options)
        {
            change();
            await subject.AssertAsync(true, what, options);
            await subject.AssertAsync(false, "Nothing changed after: " + what, options);
        }

        static void Append(string file) => File.AppendAllText(file, "\n");
        Task File_(string what, string file) => Changed(what, () => Append(file));

        await Changed("a source with other content and an older time", () =>
        {
            File.WriteAllText(subject.Fixture.SourcePath, "// A remark.\n" + Good);
            File.SetLastWriteTimeUtc(subject.Fixture.SourcePath, new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        });
        await Changed("a DLL beside the verified one", () => File.Copy(E2E.ContractsDll, Path.Combine(Path.GetDirectoryName(subject.Fixture.AssemblyPath)!, "Beside.dll")));
        await Changed("an option of the compiler", () => { }, "-p:DefineConstants=OTHER");
        await Changed("an argument of the run", () => { }, "-p:SelvageTimeoutSeconds=901");
        await File_("the lock", Path.Combine(directory, "lock.json"));
        await File_("the index of the proofs", Path.Combine(directory, "selvage.proofs.json"));
        var approved = Path.Combine(directory, "selvage.required.json");
        var approve = await subject.Fixture.RunAsync("approve", subject.Fixture.NewOut("approve"), "--required", approved);
        Assert.AreEqual(0, approve.ExitCode, approve.ToString());
        await Changed("approved rules", () => { });
        await Changed("the policy", () => File.WriteAllText(Path.Combine(directory, "selvage.config"), "{ \"release\": \"error\" }"));
        await File_("a file of the tool", Path.Combine(subject.Host, "tools", "selvage.deps.json"));
        await Changed("one file more in the directory of the tool", () => File.WriteAllText(Path.Combine(subject.Host, "tools", "more.txt"), ""));
        await Changed("another runtime", () => Directory.CreateDirectory(Path.Combine(subject.Runtimes, "99.0.0")));
        await File_("a DLL of the runtime", Directory.EnumerateFiles(subject.Runtimes, "System.Linq.dll", SearchOption.AllDirectories).First());
    }

    /// <summary>A directory for the evidence that cannot be created ends the build in one message. It says nothing about the changed source, so the last result stays outdated.</summary>
    // issue 476
    [TestMethod]
    public async Task OutputThatCannotBeUsedSettlesNothing()
    {
        var subject = Create(Good);
        await subject.AssertAsync(true, "The first build.");
        File.WriteAllText(subject.Fixture.SourcePath, Source.Replace("RETURN", "0", StringComparison.Ordinal));
        File.SetLastWriteTimeUtc(subject.Fixture.SourcePath, File.GetLastWriteTimeUtc(Path.Combine(subject.Out, "result.json")).AddTicks(1));
        var (starts, build) = await subject.BuildAsync("-p:SelvageOutput=Code.cs/evidence");
        Assert.AreNotEqual(0, build.ExitCode, build.StandardOutput);
        Assert.AreEqual(0, starts, build.StandardOutput);
        StringAssert.Contains(build.StandardOutput, "error SEL4010: ");
        Assert.DoesNotContain("MSB4018", build.StandardOutput);
        var last = LastResult.Find(subject.Fixture.ProjectPath).Result!;
        Assert.IsNotNull(last.Outdated);
    }

    /// <summary>A build that finds nothing to verify still describes itself. Otherwise a new time, as after a checkout, leaves the answers outdated for good.</summary>
    // issue 476
    [TestMethod]
    public async Task UnchangedBuildSettlesWhatOnlyLooksYounger()
    {
        var subject = Create(Good);
        var project = subject.Fixture.ProjectPath;
        await subject.AssertAsync(true, "The first build.");
        foreach (var (what, change) in new (string, Action)[]
        {
            ("a new time of a source", () => { }), ("a comment in the project file", () => File.WriteAllText(project, File.ReadAllText(project).Replace("</Project>", "<!-- A remark. --></Project>", StringComparison.Ordinal))),
        })
        {
            change();
            File.SetLastWriteTimeUtc(subject.Fixture.SourcePath, File.GetLastWriteTimeUtc(Path.Combine(subject.Out, "result.json")).AddTicks(1));
            StringAssert.Contains(LastResult.Find(project).Result!.Outdated, "is younger", what);
            await subject.AssertAsync(false, what);
            var last = LastResult.Find(project).Result!;
            Assert.AreEqual((ResultStatus.Proven, null), (last.Status, last.Outdated), what);
            Assert.IsNull(LiveProject.Read(project).Project!.Outdated(), what);
        }
    }

    /// <summary>A list that was changed or cut off, a receipt that is gone, and what always asks for a new run.</summary>
    [TestMethod]
    public async Task IncompleteRecordStartsTheTool()
    {
        var subject = Create(Good);
        var list = Path.Combine(subject.Out, "verified.inputs");
        var receipt = Path.Combine(subject.Out, "verified.txt");
        await subject.AssertAsync(true, "The first build.");

        async Task Broken(string what, Action change)
        {
            await subject.AssertAsync(false, "Before: " + what);
            change();
            await subject.AssertAsync(true, what);
        }

        await Broken("one digest in the list", () => File.WriteAllText(list, File.ReadAllText(list).Replace("sha256 ", "sha256 0", StringComparison.Ordinal)));
        await Broken("the last line of the list", () => File.WriteAllLines(list, File.ReadAllLines(list)[..^1]));
        await Broken("no list", () => File.Delete(list));
        await Broken("no receipt", () => File.Delete(receipt));
        await Broken("the receipt of another DLL", () => File.WriteAllText(receipt, File.ReadAllText(receipt).Replace(Hashing.Sha256File(subject.Fixture.AssemblyPath), new string('0', 64), StringComparison.Ordinal)));
        await subject.AssertAsync(false, "Restored.");
        await subject.AssertAsync(true, "All proofs are asked for.", "-p:SelvageReuseProofs=false");
        await subject.AssertAsync(true, "And again.", "-p:SelvageReuseProofs=false");
        Assert.IsFalse(File.Exists(list), "That run leaves no list.");
        await subject.AssertAsync(true, "The next one makes a list.");
        await subject.AssertAsync(false, "It fits.");
    }

    /// <summary>
    /// A file that vanishes after it was listed cannot be compared, so the verifier starts. A directory stands for it here: it exists when the list is made, and has no digest. It is not the last one of its list.
    /// </summary>
    // issue 459
    [TestMethod]
    public async Task FileThatHasNoDigestStartsTheTool()
    {
        var subject = Create(Good);
        var project = subject.Fixture.ProjectPath;
        File.WriteAllText(project, File.ReadAllText(project).Replace("</Project>", """
              <Target Name="ListsWhatHasNoDigest" BeforeTargets="_SelvageListsInputs">
                <ItemGroup>
                  <_SelvageRunFile Condition="'$(Vanishes)' == 'input'" Include="$(MSBuildProjectDirectory)" />
                  <_SelvageIndexFile Condition="'$(Vanishes)' == 'own'" Include="$(MSBuildProjectDirectory)" />
                </ItemGroup>
              </Target>
            </Project>
            """, StringComparison.Ordinal));
        await subject.AssertAsync(true, "The first build.");
        foreach (var list in new[] { "input", "own" })
        {
            await subject.AssertAsync(false, "Before: " + list);
            await subject.AssertAsync(true, list, "-p:Vanishes=" + list);
            Assert.IsFalse(File.Exists(Path.Combine(subject.Out, "verified.inputs")), "That run leaves no list.");
            await subject.AssertAsync(true, "The next one makes a list.");
        }
    }

    [TestMethod]
    public async Task ProjectInSelvageProjectIsAlwaysVerified()
    {
        var subject = Create(Good);
        BuildTests.AddProperties(subject.Fixture, "", $"""<SelvageProject Include="{Fixture.Create("Other", "public static class Other { }").ProjectPath}" />""");
        await subject.AssertAsync(true, "The first build.");
        await subject.AssertAsync(true, "The inputs of the other project are not known here.");
    }

    [TestMethod]
    public async Task FailedBuildIsRepeatedAndACompileErrorLeavesNoReceipt()
    {
        var subject = Create(Source.Replace("RETURN", "a + 1", StringComparison.Ordinal));
        for (var i = 0; i < 2; i++)
        {
            var (starts, build) = await subject.BuildAsync();
            Assert.AreNotEqual(0, build.ExitCode);
            Assert.AreNotEqual(0, starts, build.StandardOutput);
            StringAssert.Contains(build.StandardOutput, "error SEL2001");
        }

        File.WriteAllText(subject.Fixture.SourcePath, Good);
        await subject.AssertAsync(true, "Corrected.");
        File.WriteAllText(subject.Fixture.SourcePath, "no code");
        Assert.AreNotEqual(0, (await subject.BuildAsync()).Build.ExitCode);
        Assert.IsFalse(File.Exists(Path.Combine(subject.Out, "verified.txt")));
        File.WriteAllText(subject.Fixture.SourcePath, Good);
        await subject.AssertAsync(true, "The build before did not reach the verification.");
        await subject.AssertAsync(false, "Nothing changed.");
    }

    /// <summary>A rule that is not proven is reported by every build, also where the policy makes it a warning and the build ends well.</summary>
    [TestMethod]
    public async Task RuleThatIsOnlyAWarningIsReportedByEveryBuild()
    {
        var subject = Create(Source.Replace("RETURN", "a + 1", StringComparison.Ordinal));
        File.WriteAllText(Path.Combine(subject.Fixture.Directory, "selvage.config"), """{"release":"warning"}""");
        for (var i = 0; i < 2; i++)
        {
            var (starts, build) = await subject.BuildAsync();
            Assert.AreEqual(0, build.ExitCode, build.StandardOutput);
            Assert.AreNotEqual(0, starts, build.StandardOutput);
            StringAssert.Contains(build.StandardOutput, "warning SEL2001");
        }
    }

    [TestMethod]
    public async Task PublishAfterASkippedVerificationDeliversOnlyTheProvenDll()
    {
        var subject = Create(Good);
        await subject.AssertAsync(true, "The first build.");
        await subject.AssertAsync(false, "Nothing changed.");
        var target = Path.Combine(subject.Fixture.Directory, "published");
        Task<ProcessResult> Publish(params string[] options) => BuildTests.DotnetAsync("publish", subject.Fixture, ["-c", "Release", "-o", target, .. options]);

        foreach (var options in new string[][] { [], ["--no-build"] })
        {
            var publish = await Publish(options);
            Assert.AreEqual(0, publish.ExitCode, publish.StandardOutput);
            Assert.AreEqual(Hashing.Sha256File(subject.Fixture.AssemblyPath), Hashing.Sha256File(Path.Combine(target, "Delivery.dll")));
        }

        File.Copy(E2E.ContractsDll, Path.Combine(subject.Fixture.Directory, "obj", "Release", "net11.0", "Delivery.dll"), overwrite: true);
        var swapped = await Publish("--no-build");
        Assert.AreNotEqual(0, swapped.ExitCode, swapped.StandardOutput);
        StringAssert.Contains(swapped.StandardOutput, "error SEL4024");
    }

    /// <summary>The optimised form of a Debug build is kept as well.</summary>
    [TestMethod]
    public async Task DebugBuildWithoutAChangeStartsNothing()
    {
        var subject = Create(Good);
        await subject.AssertAsync(true, "The first build.", "-c", "Debug");
        await subject.AssertAsync(false, "Nothing changed.", "-c", "Debug");
        File.WriteAllText(subject.Fixture.SourcePath, "// A remark.\n" + Good);
        await subject.AssertAsync(true, "A source changed.", "-c", "Debug");
    }
}
