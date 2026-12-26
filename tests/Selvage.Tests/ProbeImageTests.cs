using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using Microsoft.CodeAnalysis;
using Selvage.Cli.Pipeline;

namespace Selvage.Tests;

/// <summary>
/// The search runs a DLL for the other 64-bit architecture as well (ADR-39). The tests take the one this machine does not have. The child process
/// loads into this process, so the subjects lie in the output directory of the test run.
/// </summary>
[TestClass]
public sealed class ProbeImageTests
{
    private const string Source = "public static class S { public static int Twice(int a) => checked(a * 2); }";

    private static readonly Architecture Own = RuntimeInformation.ProcessArchitecture;
    private static readonly Platform Other = Own == Architecture.X64 ? Platform.Arm64 : Platform.X64;

    [TestMethod]
    [DataRow(Platform.Arm64, Architecture.X64, Machine.Amd64)]
    [DataRow(Platform.X64, Architecture.Arm64, Machine.Arm64)]
    public void OnlyTheMachineOfTheHeaderIsAdapted(Platform built, Architecture process, Machine expected)
    {
        var image = TestAssemblies.Compile("S", Source, built);
        var before = (byte[])image.Clone();

        var adapted = ProbeImage.Adapted(image, process)!;

        CollectionAssert.AreEqual(before, image, "The image of the file is not touched.");
        using var pe = new PEReader(new MemoryStream(adapted));
        Assert.AreEqual(expected, pe.PEHeaders.CoffHeader.Machine);
        // 0x8664 and 0xAA64 have one of their two bytes in common.
        CollectionAssert.AreEqual(new[] { pe.PEHeaders.CoffHeaderStartOffset + 1 }, Enumerable.Range(0, image.Length).Where(i => image[i] != adapted[i]).ToArray());
        Assert.HasCount(image.Length, adapted);
    }

    [TestMethod]
    [DataRow(Platform.X64, Architecture.X64, DisplayName = "built for this process, x64")]
    [DataRow(Platform.Arm64, Architecture.Arm64, DisplayName = "built for this process, arm64")]
    [DataRow(Platform.AnyCpu, Architecture.X64, DisplayName = "built for every architecture")]
    [DataRow(Platform.X86, Architecture.X64, DisplayName = "x86 on x64")]
    [DataRow(Platform.Arm, Architecture.Arm64, DisplayName = "arm on arm64")]
    [DataRow(Platform.Arm64, Architecture.X86, DisplayName = "a process of 32 bits")]
    [DataRow(Platform.Itanium, Architecture.X64, DisplayName = "another architecture of 64 bits")]
    public void EverythingElseIsLoadedFromItsFile(Platform built, Architecture process)
    {
        var image = TestAssemblies.Compile("S", Source, built);

        Assert.IsNull(ProbeImage.Adapted(image, process));
        Assert.IsNull(ProbeImage.Note("S.dll", image, process));
    }

    [TestMethod]
    public void ImageWithNativeCodeIsNeverAdapted()
    {
        var image = TestAssemblies.Compile("S", Source, Platform.Arm64);
        Assert.IsNotNull(ProbeImage.Adapted(image, Architecture.X64), "Neighbouring case, the DLL of the compiler.");

        Assert.IsNull(ProbeImage.Adapted(TestAssemblies.WithCliHeader(image, CorFlags.ILOnly, 148), Architecture.X64), "It names a native header.");
        Assert.IsNull(ProbeImage.Adapted(TestAssemblies.WithCliHeader(image, CorFlags.ILLibrary, 0), Architecture.X64), "It does not claim to be pure IL.");
        Assert.IsNull(ProbeImage.Adapted(TestAssemblies.WithMachine(TestAssemblies.NativeImage(), (int)Machine.Arm64), Architecture.X64), "It has no IL at all.");
        Assert.IsNull(ProbeImage.Adapted(TestAssemblies.WithMachine(TestAssemblies.Compile("S", Source), (int)Machine.Arm64), Architecture.X64), "Its header has the form for 32 bits.");
        Assert.ThrowsExactly<BadImageFormatException>(() => ProbeImage.Adapted([1, 2, 3], Architecture.X64), "No image at all.");
    }

    [TestMethod]
    public void NoteAndRefusalNameBothArchitectures()
    {
        byte[] Built(Platform platform) => TestAssemblies.Compile("S", Source, platform);

        Assert.AreEqual("The search ran the IL of S.dll on x64; the DLL is built for arm64.", ProbeImage.Note("S.dll", Built(Platform.Arm64), Architecture.X64));
        Assert.AreEqual("The search ran the IL of S.dll on arm64; the DLL is built for x64.", ProbeImage.Note("S.dll", Built(Platform.X64), Architecture.Arm64));
        foreach (var (platform, name) in new[] { (Platform.X86, "x86"), (Platform.Arm, "arm"), (Platform.Itanium, "another platform") })
        {
            Assert.AreEqual(Refusal("S.dll", name, "x64"), ProbeImage.Refusal("S.dll", Built(platform), Architecture.X64));
            foreach (var native in new[] { TestAssemblies.WithCliHeader(Built(platform), CorFlags.ILOnly, 148), TestAssemblies.WithCliHeader(Built(platform), CorFlags.ILLibrary, 0) })
            {
                Assert.AreEqual(Refusal("S.dll", name, "x64", native: true), ProbeImage.Refusal("S.dll", native, Architecture.X64), "PlatformTarget does not remove native code.");
            }
        }
    }

    private static string Refusal(string file, string built, string? process = null, bool native = false)
        => $"{file} is built for {built} and cannot be run in this process ({process ?? Own.ToString().ToLowerInvariant()}), so no counterexample can be searched. "
            + (native
                ? "It contains native code, as a ReadyToRun DLL does: the search needs its build without native code, or the one for this platform, for example with the RuntimeIdentifier of this machine."
                : "Set <PlatformTarget>AnyCPU</PlatformTarget> in its project.");

    private const string Dependency = "namespace Dep { public enum Light { Red, Green = 4 } public static class D { public static int Inc(int a) => a + 1; } }";

    private const string Subject = """
        using System.Runtime.InteropServices;
        public static class S
        {
            [DllImport("selvage-has-no-such-library")] private static extern int Outside(int a);
            public static int Twice(int a) => checked(a * 2);
            public static int Next(int a) => Dep.D.Inc(a);
            public static Dep.Light Same(Dep.Light a) => a;
            public static int Native(int a) => Outside(a);
            public static int Own(int a) => throw new System.DllNotFoundException();
            public static int Both(int a) => Dep.D.Inc(a) + Later(a);
            private static int Later(int a) => More.M.Inc(a);
        }
        """;

    /// <summary>Calls the child with a subject and what lies next to it.</summary>
    private static (int Exit, string Out, string Error) Child(string method, string types, string input, byte[] subject, byte[]? dep = null, byte[]? more = null)
    {
        var directory = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "probe-image", Guid.NewGuid().ToString("N"))).FullName;
        var path = Path.Combine(directory, "Subject.dll");
        File.WriteAllBytes(path, subject);
        if (dep is not null)
        {
            File.WriteAllBytes(Path.Combine(directory, "Dep.dll"), dep);
        }

        if (more is not null)
        {
            File.WriteAllBytes(Path.Combine(directory, "More.dll"), more);
        }

        var lines = Path.Combine(directory, "input.txt");
        File.WriteAllLines(lines, [input]);
        using var state = new ProcessState();
        var exit = Prober.RunChild([path, "S", method, types, lines]);
        return (exit, state.Out, state.Error);
    }

    /// <summary>The optimised form of a build lies in a directory of its own, and what it refers to lies in the output directory of the build.</summary>
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void ReferencedDllIsFoundInTheNamedDirectory(bool named)
    {
        var directory = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "probe-image", Guid.NewGuid().ToString("N"))).FullName;
        var form = Directory.CreateDirectory(Path.Combine(directory, "form")).FullName;
        var output = Directory.CreateDirectory(Path.Combine(directory, "bin")).FullName;
        var subject = Path.Combine(form, "Subject.dll");
        File.WriteAllBytes(subject, SubjectFor(Platform.AnyCpu));
        File.WriteAllBytes(Path.Combine(output, "Dep.dll"), Dep(Platform.AnyCpu));
        var lines = Path.Combine(directory, "input.txt");
        File.WriteAllLines(lines, ["1"]);
        using var state = new ProcessState();

        var exit = Prober.RunChild([.. named ? ["--beside", output] : Array.Empty<string>(), subject, "S", "Next", "Int32", lines]);

        Assert.AreEqual(named ? 0 : ExitCodes.TechnicalError, exit, state.Out + state.Error);
    }

    private static byte[] Dep(Platform platform, string version = "1.0.0.0") => TestAssemblies.Compile("Dep", $"[assembly: System.Reflection.AssemblyVersion(\"{version}\")] {Dependency}", platform);

    /// <summary>It asks for a later version of its neighbour than the one that is there.</summary>
    private static byte[] More(Platform platform) => TestAssemblies.Compile("More", "namespace More { public static class M { public static int Inc(int a) => Dep.D.Inc(a); } }", platform, references: Dep(platform, "2.0.0.0"));

    private static byte[] SubjectFor(Platform platform) => TestAssemblies.Compile("Subject", Subject, platform, references: [Dep(platform), More(platform)]);

    private static void AssertFails(string expected, (int Exit, string Out, string Error) run)
        => Assert.AreEqual((ExitCodes.TechnicalError, "", "probe: " + expected + "\n"), run);

    [TestMethod]
    public void ChildRunsTheDllOfTheOtherArchitectureWithItsNeighbours()
    {
        foreach (var platform in new[] { Other, Platform.AnyCpu })
        {
            Assert.AreEqual((0, "ok 10\n", ""), Child("Twice", "Int32", "5", SubjectFor(platform)));
            Assert.AreEqual((0, "throw System.OverflowException\n", ""), Child("Twice", "Int32", "2147483647", SubjectFor(platform)));
            Assert.AreEqual((0, "ok 6\n", ""), Child("Next", "Int32", "5", SubjectFor(platform), Dep(platform)));
            Assert.AreEqual((0, "ok 4\n", ""), Child("Same", "Dep.Light", "4", SubjectFor(platform), Dep(platform)));
            Assert.AreEqual((0, "ok 12\n", ""), Child("Both", "Int32", "5", SubjectFor(platform), Dep(platform), More(platform)), "The same neighbour is asked for twice.");
        }

        Assert.AreEqual((0, "ok 6\n", ""), Child("Next", "Int32", "5", SubjectFor(Platform.AnyCpu), Dep(Other)), "Only the neighbour is built for the other architecture.");
    }

    [TestMethod]
    public void ChildNamesTheDllThatThisMachineCannotRun()
        => AssertFails(Refusal("Subject.dll", "x86"), Child("Twice", "Int32", "5", SubjectFor(Platform.X86)));

    /// <summary>That a neighbour does not run here is no behaviour of the method; before, the exception of the runtime counted as a counterexample.</summary>
    [TestMethod]
    public void NeighbourThatThisMachineCannotRunRefutesNothing()
    {
        AssertFails(Refusal("Dep.dll", "x86"), Child("Next", "Int32", "5", SubjectFor(Platform.AnyCpu), Dep(Platform.X86)));
        AssertFails(Refusal("Dep.dll", "x86"), Child("Same", "Dep.Light", "4", SubjectFor(Platform.AnyCpu), Dep(Platform.X86)));

        // A ReadyToRun image for Linux on arm64 or x64 has the system in the field of the architecture. It is not adapted.
        var native = TestAssemblies.WithMachine(TestAssemblies.WithCliHeader(Dep(Other), CorFlags.ILLibrary, 148), (Own == Architecture.X64 ? 0xAA64 : 0x8664) ^ 0x7B79);
        AssertFails(Refusal("Dep.dll", "another platform", native: true), Child("Next", "Int32", "5", SubjectFor(Platform.AnyCpu), native));

        // A file that is no assembly is one on no machine.
        foreach (var image in new[] { [1, 2, 3], TestAssemblies.WithMachine(TestAssemblies.NativeImage(), (int)Machine.Arm) })
        {
            Assert.AreEqual((0, "throw System.BadImageFormatException\n", ""), Child("Next", "Int32", "5", SubjectFor(Platform.AnyCpu), image));
        }
    }

    [TestMethod]
    public void NativeLibraryThatThisMachineDoesNotFindRefutesNothing()
    {
        AssertFails("The method needs the native library 'selvage-has-no-such-library', which this machine cannot load.", Child("Native", "Int32", "5", SubjectFor(Other)));
        Assert.AreEqual((0, "throw System.DllNotFoundException\n", ""), Child("Own", "Int32", "5", SubjectFor(Other)), "The same exception from the method itself is its behaviour.");
    }
}
