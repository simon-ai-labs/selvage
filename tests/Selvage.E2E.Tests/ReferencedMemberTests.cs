using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Selvage.E2E.Tests;

/// <summary>
/// Members of other assemblies in front of a <c>throw</c>. The proof never comes to them, but the runtime looks for them when it compiles the method and throws for every call if one is not there (issue 288).
/// </summary>
[TestClass]
public sealed class ReferencedMemberTests
{
    /// <summary>The call that nothing tries by chance: 123456789 * 7 is 864197523.</summary>
    private static string Rule(string message, string usings = "") => $$"""
        using System;
        using Selvage;
        {{usings}}

        public static class Shop
        {
            [Verify]
            public static bool Pos(int n)
            {
                Spec.Requires(n >= 0);
                Spec.Ensures((bool r) => r);

                if (unchecked(n * 7) == 864197523) return Slow(n, null);
                return true;
            }

            static bool Slow(int n, string? a) { if (n < 0) throw new ArgumentException({{message}}); return true; }
        }
        """;

    private static object? Call(byte[] image, byte[]? library = null, byte[]? middle = null)
    {
        var context = new AssemblyLoadContext("referenced members", isCollectible: false);
        context.Resolving += (c, name) => (name.Name == "Domain" ? library : name.Name == "Middle" ? middle : null) is { } found ? c.LoadFromStream(new MemoryStream(found)) : null;
        return context.LoadFromStream(new MemoryStream(image)).GetType("Shop")!.GetMethod("Pos")!.Invoke(null, [123456789]);
    }

    /// <summary>
    /// Writes another version of a library in the place of the one that a build put there. Only its DLL is needed, so the compiler is called here and no project is built; it gets what a build for
    /// net11.0 gives it: the reference assemblies of .NET, Release, and the version that the SDK writes.
    /// </summary>
    // issue 564
    private static void WriteLibrary(string path, string source, params string[] libraries)
    {
        var packs = Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "..", "..", "..", "packs", "Microsoft.NETCore.App.Ref");
        var references = Directory.GetDirectories(packs, $"{Environment.Version.Major}.*").Max(StringComparer.Ordinal)!;
        var emit = CSharpCompilation.Create(Path.GetFileNameWithoutExtension(path),
            [CSharpSyntaxTree.ParseText(source), CSharpSyntaxTree.ParseText("[assembly: System.Reflection.AssemblyVersion(\"1.0.0.0\")]")],
            Directory.GetFiles(Path.Combine(references, "ref", $"net{Environment.Version.Major}.0"), "*.dll").Concat(libraries).Select(f => MetadataReference.CreateFromFile(f)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release, nullableContextOptions: NullableContextOptions.Enable)).Emit(path);
        Assert.IsTrue(emit.Success, string.Join("\n", emit.Diagnostics));
    }

    private static void IsRefused(Fixture fixture, CliResult run, string reason)
    {
        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        Assert.IsTrue(run.Out.Split('\n').Any(l => l.StartsWith(fixture.SourcePath + "(8,24)", StringComparison.Ordinal) && l.Contains("SEL1101", StringComparison.Ordinal) && l.Contains(reason, StringComparison.Ordinal)), run.ToString());
    }

    /// <summary>The example of the issue: the reference to <c>string.Trim</c> says that it returns an <c>object</c>.</summary>
    [TestMethod]
    public async Task MemberOfNetInFrontOfAThrowWithAnotherSignatureIsRefused()
    {
        var fixture = Fixture.Create("Trimmed", Rule("a!.Trim()"));
        var compiled = await fixture.RunAsync("verify", fixture.NewOut("compiled"));
        Assert.AreEqual(ExitCodes.Fulfilled, compiled.ExitCode, "Neighbouring case, the DLL of the compiler: " + compiled);

        var image = File.ReadAllBytes(fixture.AssemblyPath);
        Assert.AreEqual(true, Call(image));
        // An instance method without parameters that returns a string, with its length in front (ECMA-335 II.23.2.2).
        byte[] signature = [3, 0x20, 0, 0x0E];
        image[image.AsSpan().IndexOf(signature) + 3] = 0x1C;
        var thrown = Assert.ThrowsExactly<System.Reflection.TargetInvocationException>(() => Call(image));
        Assert.IsInstanceOfType<MissingMethodException>(thrown.InnerException, "The rule is false for the changed DLL.");
        var changed = fixture.WithImage(image);

        IsRefused(fixture, await fixture.RunAsync("verify", fixture.NewOut("changed"), "--format", "msbuild", "--assembly", "Trimmed=" + changed),
            "Shop::Slow uses System.String::Trim with parameters or a result that .NET does not have there (IL offset ");
    }

    /// <summary>No DLL is changed here: a later version of a library, put next to the DLL, no longer has the method.</summary>
    [TestMethod]
    public async Task MemberThatALaterVersionOfALibraryDoesNotHaveIsRefused()
    {
        const string text = "namespace Domain; public static class Text { public static string Of(int n) => \"\"; }";
        var domain = Fixture.Create("Domain", text);
        var fixture = Fixture.Create("Shop", Rule("Text.Of(n)", "using Domain;"));
        File.WriteAllText(fixture.ProjectPath, File.ReadAllText(fixture.ProjectPath).Replace("<ItemGroup>", $"<ItemGroup><ProjectReference Include=\"{domain.ProjectPath}\" />", StringComparison.Ordinal));
        var outDir = fixture.NewOut();
        var compiled = await fixture.RunAsync("verify", outDir);
        Assert.AreEqual(ExitCodes.Fulfilled, compiled.ExitCode, compiled.ToString());
        Assert.AreEqual(ExitCodes.Fulfilled, (await fixture.RunAsync("check", outDir)).ExitCode);
        var image = File.ReadAllBytes(fixture.AssemblyPath);
        var neighbour = Path.Combine(Path.GetDirectoryName(fixture.AssemblyPath)!, "Domain.dll");
        Assert.AreEqual(true, Call(image, File.ReadAllBytes(neighbour)));

        WriteLibrary(neighbour, text.Replace("Of(int n)", "Of(long n)", StringComparison.Ordinal));
        var thrown = Assert.ThrowsExactly<System.Reflection.TargetInvocationException>(() => Call(image, File.ReadAllBytes(neighbour)));
        Assert.IsInstanceOfType<MissingMethodException>(thrown.InnerException, "The rule is false with the later version.");

        var check = await fixture.RunAsync("check", outDir);
        Assert.AreEqual(ExitCodes.TechnicalError, check.ExitCode, "The proof from before: " + check);
        IsRefused(fixture, await fixture.RunAsync("verify", fixture.NewOut("later"), "--format", "msbuild", "--assembly", "Shop=" + fixture.AssemblyPath),
            "Shop::Slow uses Domain.Text::Of with parameters or a result that Domain.dll does not have there (IL offset ");

        File.Delete(neighbour);
        IsRefused(fixture, await fixture.RunAsync("verify", fixture.NewOut("gone"), "--format", "msbuild", "--assembly", "Shop=" + fixture.AssemblyPath),
            "Shop::Slow uses Domain.Text::Of, but Domain.dll is neither next to the DLL nor part of .NET (IL offset ");
    }

    /// <summary>The DLL names nothing that is gone, but the later version of the library has something else under the name: a struct in the place of a class, a method that is not virtual, a class in the place of an interface.</summary>
    [TestMethod]
    [DataRow("\"bad: \" + new Note(n)", "public class Note { public Note(int a) { } }", "public struct Note { public Note(int a) { } }", typeof(InvalidProgramException), "Shop::Slow uses Domain.Note::.ctor, but its type is a struct in Domain.dll (IL offset ")]
    [DataRow("new K().ToString()", "public interface IGo { void Go(); }", "public interface IGo { sealed void Go() { } }", typeof(MissingMethodException), "Shop::Slow needs K, a type that may not load")]
    [DataRow("new K().ToString()", "public interface IGo { void Go(); }", "public class IGo { }", typeof(TypeLoadException), "Shop::Slow needs K, a type that may not load")]
    public async Task TypeThatIsAnotherOneInALaterVersionOfALibraryIsRefused(string message, string before, string after, Type exception, string reason)
    {
        var domain = Fixture.Create("Domain", "namespace Domain; " + before);
        var fixture = Fixture.Create("Shop", Rule(message, "using Domain;") + (message.Contains('K', StringComparison.Ordinal) ? "\npublic class K : IGo { void IGo.Go() { } }\n" : ""));
        File.WriteAllText(fixture.ProjectPath, File.ReadAllText(fixture.ProjectPath).Replace("<ItemGroup>", $"<ItemGroup><ProjectReference Include=\"{domain.ProjectPath}\" />", StringComparison.Ordinal));
        var outDir = fixture.NewOut();
        var compiled = await fixture.RunAsync("verify", outDir);
        Assert.AreEqual(ExitCodes.Fulfilled, compiled.ExitCode, compiled.ToString());
        var image = File.ReadAllBytes(fixture.AssemblyPath);
        var neighbour = Path.Combine(Path.GetDirectoryName(fixture.AssemblyPath)!, "Domain.dll");
        Assert.AreEqual(true, Call(image, File.ReadAllBytes(neighbour)));

        WriteLibrary(neighbour, "namespace Domain; " + after);
        var thrown = Assert.ThrowsExactly<System.Reflection.TargetInvocationException>(() => Call(image, File.ReadAllBytes(neighbour)));
        Assert.IsInstanceOfType(thrown.InnerException, exception, "The rule is false with the later version.");

        Assert.AreEqual(ExitCodes.TechnicalError, (await fixture.RunAsync("check", outDir)).ExitCode, "The proof from before.");
        IsRefused(fixture, await fixture.RunAsync("verify", fixture.NewOut("later"), "--format", "msbuild", "--assembly", "Shop=" + fixture.AssemblyPath), reason);
    }

    /// <summary>
    /// One DLL and nothing but C# (issue 320): a type parameter that is a class only by way of another one, in the entries of an array. .NET 11.0.1 ends the process at the call, with a fault in its own memory, so the test does not call it.
    /// With <c>class</c> at the type parameter itself the type loads.
    /// </summary>
    [TestMethod]
    public async Task ATypeThatEndsTheRuntimeIsRefused()
    {
        var source = Rule("K.Text()", "using System.Collections.Generic;") + "\npublic class Go { } public class Only<T> where T : IEnumerable<Go> { } public class Both<T, U> : Only<T[]> where T : class, U where U : Go { } public class K : Both<Go, Go> { public static string Text() => \"\"; }\n";
        var neighbour = Fixture.Create("Shop", source);
        var loaded = await neighbour.RunAsync("verify", neighbour.NewOut());
        Assert.AreEqual(ExitCodes.Fulfilled, loaded.ExitCode, "Neighbouring case: " + loaded);
        Assert.AreEqual(true, Call(File.ReadAllBytes(neighbour.AssemblyPath)));

        var fixture = Fixture.Create("Shop", source.Replace("where T : class, U", "where T : U", StringComparison.Ordinal));
        IsRefused(fixture, await fixture.RunAsync("verify", fixture.NewOut(), "--format", "msbuild"), "Shop::Slow needs Only`1, whose type parameter T does not take T[] in the assembly");
    }

    /// <summary>
    /// The same with a type argument that has code for a static method, while an interface between the two says that there is none (issue 320). The runtime takes no interface like that, but it takes a class.
    /// </summary>
    [TestMethod]
    public async Task ATypeArgumentWithoutTheStaticMethodOfItsConstraintIsRefused()
    {
        var source = Rule("K.Text()") + "\npublic interface IHas { static abstract int G(); } public interface IAgain : IHas { static abstract int IHas.G(); } public class Low : IAgain { static int IHas.G() => 1; } public class Needs<T> where T : IAgain { } public class K : Needs<Low> { public static string Text() => \"\"; }\n";
        var neighbour = Fixture.Create("Shop", source);
        var loaded = await neighbour.RunAsync("verify", neighbour.NewOut());
        Assert.AreEqual(ExitCodes.Fulfilled, loaded.ExitCode, "Neighbouring case: " + loaded);
        Assert.AreEqual(true, Call(File.ReadAllBytes(neighbour.AssemblyPath)));

        var fixture = Fixture.Create("Shop", source.Replace("class Low", "interface Low", StringComparison.Ordinal));
        IsRefused(fixture, await fixture.RunAsync("verify", fixture.NewOut(), "--format", "msbuild"), "Shop::Slow needs Needs`1, whose type parameter T does not take Low in the assembly");
        var thrown = Assert.ThrowsExactly<System.Reflection.TargetInvocationException>(() => Call(File.ReadAllBytes(fixture.AssemblyPath)));
        Assert.IsInstanceOfType<TypeLoadException>(thrown.InnerException, "The rule is false.");
    }

    /// <summary>
    /// Two libraries, each in a later version that was compiled against the first one of the other: the interfaces are above each other (issue 320). C# compiles all four, and each later version alone does no harm.
    /// </summary>
    [TestMethod]
    public async Task InterfacesOfTwoLibrariesAboveEachOtherAreRefused()
    {
        const string first = "namespace Domain; public interface IOne", second = "namespace Middle; public interface ITwo";
        var (domain, middle) = (Fixture.Create("Domain", first + " { }"), Fixture.Create("Middle", second + " { }"));
        var fixture = Fixture.Create("Shop", Rule("K.Text()") + "\npublic class K : Domain.IOne, Middle.ITwo { public static string Text() => \"\"; }\n");
        AddReference(fixture, domain);
        AddReference(fixture, middle);
        var compiled = await fixture.RunAsync("verify", fixture.NewOut());
        Assert.AreEqual(ExitCodes.Fulfilled, compiled.ExitCode, compiled.ToString());

        var directory = Path.GetDirectoryName(fixture.AssemblyPath)!;
        var later = E2E.NewDirectory("later");
        WriteLibrary(Path.Combine(later, "Domain.dll"), first + " : Middle.ITwo { }", Path.Combine(directory, "Middle.dll"));
        WriteLibrary(Path.Combine(later, "Middle.dll"), second + " : Domain.IOne { }", Path.Combine(directory, "Domain.dll"));
        foreach (var name in new[] { "Domain.dll", "Middle.dll" })
        {
            if (name == "Middle.dll")
            {
                Assert.AreEqual(true, Called());
                var alone = await fixture.RunAsync("verify", fixture.NewOut("alone"), "--assembly", "Shop=" + fixture.AssemblyPath);
                Assert.AreEqual(ExitCodes.Fulfilled, alone.ExitCode, "Neighbouring case, one later version: " + alone);
            }

            File.Copy(Path.Combine(later, name), Path.Combine(directory, name), overwrite: true);
        }

        var thrown = Assert.ThrowsExactly<System.Reflection.TargetInvocationException>(() => Called());
        Assert.IsInstanceOfType<TypeLoadException>(thrown.InnerException, "The rule is false with both later versions.");
        IsRefused(fixture, await fixture.RunAsync("verify", fixture.NewOut("later"), "--format", "msbuild", "--assembly", "Shop=" + fixture.AssemblyPath), "Shop::Slow needs Middle.ITwo, an interface that is above itself");

        object? Called() => Call(File.ReadAllBytes(fixture.AssemblyPath), File.ReadAllBytes(Path.Combine(directory, "Domain.dll")), File.ReadAllBytes(Path.Combine(directory, "Middle.dll")));
    }

    /// <summary>
    /// The method of the library is there, and .NET throws when it compiles the call (issue 320). No file is changed. The last one is a short method that becomes a part of the one that calls it, because that is optimized at once.
    /// </summary>
    [TestMethod]
    [DataRow("Text.Of(__arglist())", "Text.Of()", "public static string Of(__arglist) => \"\"; public static string Of() => \"\";", "", typeof(InvalidProgramException), "but it takes any number of arguments (__arglist), which .NET supports only on Windows", DisplayName = "any number of arguments")]
    [DataRow("(Text.Native(n) > 0 ? \"a\" : \"b\")", "Text.Kept(n)", Imports, "", typeof(DllNotFoundException), "but it is a native method in Domain.dll", DisplayName = "a native method")]
    [DataRow("(Text.Native(n) > 0 ? \"a\" : \"b\")", "(Text.Native(n) > 0 ? \"b\" : \"a\")", Wrapped, "[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)] ", typeof(DllNotFoundException),
        "but Domain.dll has a native method with SuppressGCTransition, for which .NET looks before the call", DisplayName = "a method that calls a native one")]
    public async Task AMethodOfALibraryThatCannotBeCalledIsRefused(string message, string neighbour, string members, string mark, Type exception, string reason)
    {
        string Source(string of) => Rule(of, "using Domain;").Replace("static bool Slow", mark + "static bool Slow", StringComparison.Ordinal);
        var other = Fixture.Create("Domain", $"namespace Domain; public static class Text {{ {members.Replace("[System.Runtime.InteropServices.SuppressGCTransition] ", "", StringComparison.Ordinal)} }}");
        var near = Fixture.Create("Shop", Source(neighbour));
        AddReference(near, other);
        var accepted = await near.RunAsync("verify", near.NewOut());
        Assert.AreEqual(ExitCodes.Fulfilled, accepted.ExitCode, "Neighbouring case: " + accepted);
        Assert.AreEqual(true, Call(File.ReadAllBytes(near.AssemblyPath), File.ReadAllBytes(other.AssemblyPath)));

        var domain = Fixture.Create("Domain", $"namespace Domain; public static class Text {{ {members} }}");
        var fixture = Fixture.Create("Shop", Source(message));
        AddReference(fixture, domain);
        IsRefused(fixture, await fixture.RunAsync("verify", fixture.NewOut(), "--format", "msbuild"), "Shop::Slow uses Domain.Text::" + (message.Contains("Native", StringComparison.Ordinal) ? "Native, " : "Of, ") + reason);
        if (exception == typeof(InvalidProgramException) && OperatingSystem.IsWindows())
        {
            Assert.AreEqual(true, Call(File.ReadAllBytes(fixture.AssemblyPath), File.ReadAllBytes(domain.AssemblyPath)), "Only .NET on Windows has such methods.");
            return;
        }

        // issue 448
        var alone = await CallAloneAsync(fixture, domain);
        Assert.AreNotEqual(0, alone.ExitCode, "The rule is false: " + alone.StandardOutput);
        StringAssert.Contains(alone.StandardError, "Unhandled exception. " + exception.FullName);
        var fine = await CallAloneAsync(near, other);
        Assert.AreEqual("True", fine.StandardOutput.Trim(), fine.StandardError);
    }

    /// <summary>
    /// The same call as <see cref="Call"/>, in a process of its own without a profiler. The one that measures the coverage keeps the runtime from taking a short method into the one that calls it,
    /// so in this process a call that no input comes to would not be compiled.
    /// </summary>
    private static async Task<ProcessResult> CallAloneAsync(Fixture fixture, Fixture library)
    {
        var directory = Directory.CreateDirectory(Path.Combine(fixture.Directory, "alone")).FullName;
        var shop = Path.Combine(directory, "Shop.dll");
        File.Copy(fixture.AssemblyPath, shop);
        File.Copy(library.AssemblyPath, Path.Combine(directory, "Domain.dll"));
        var runtime = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        var references = new[] { typeof(object).Assembly.Location, Path.Combine(runtime, "System.Runtime.dll"), Path.Combine(runtime, "System.Console.dll"), shop };
        var program = Path.Combine(directory, "Caller.dll");
        var emit = CSharpCompilation.Create("Caller", [CSharpSyntaxTree.ParseText("System.Console.Write(Shop.Pos(123456789));")], references.Select(f => MetadataReference.CreateFromFile(f)),
            new CSharpCompilationOptions(OutputKind.ConsoleApplication)).Emit(program);
        Assert.IsTrue(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));
        File.WriteAllText(Path.ChangeExtension(program, ".runtimeconfig.json"), """{ "runtimeOptions": { "tfm": "net11.0", "framework": { "name": "Microsoft.NETCore.App", "version": "11.0.0" } } }""");
        return await ProcessRunner.RunAsync("dotnet", [program], directory, TimeSpan.FromMinutes(5), new Dictionary<string, string?> { ["CORECLR_ENABLE_PROFILING"] = "0" });
    }

    private const string Import = "[System.Runtime.InteropServices.DllImport(\"selvage-has-no-such-library\")] ";
    private const string Imports = "[System.Runtime.InteropServices.SuppressGCTransition] " + Import + "public static extern int Native(int a); public static string Kept(int a) => \"\";";
    private const string Wrapped = "[System.Runtime.InteropServices.SuppressGCTransition] " + Import + "static extern int Outside(int a); public static int Native(int a) => Outside(a);";

    private static void AddReference(Fixture from, Fixture to)
        => File.WriteAllText(from.ProjectPath, File.ReadAllText(from.ProjectPath).Replace("<ItemGroup>", $"<ItemGroup><ProjectReference Include=\"{to.ProjectPath}\" />", StringComparison.Ordinal));

    /// <summary>The example of issue 324: a static method that nobody calls also has the flag for a virtual one. .NET loads no class with such a method, and with a flag that only says something to compilers it does.</summary>
    [TestMethod]
    public async Task AClassWithFlagsThatContradictEachOtherIsRefused()
    {
        var fixture = Fixture.Create("Shop", Rule("new Box().ToString()") + "\npublic sealed class Box { public int Held; public static int Unused() => 0; }\n");
        var compiled = await fixture.RunAsync("verify", fixture.NewOut("compiled"));
        Assert.AreEqual(ExitCodes.Fulfilled, compiled.ExitCode, compiled.ToString());
        var image = File.ReadAllBytes(fixture.AssemblyPath);

        var neighbour = WithFlag(MethodAttributes.SpecialName);
        Assert.AreEqual(true, Call(neighbour));
        var loaded = await fixture.RunAsync("verify", fixture.NewOut("neighbour"), "--assembly", "Shop=" + fixture.WithImage(neighbour));
        Assert.AreEqual(ExitCodes.Fulfilled, loaded.ExitCode, "Neighbouring case: " + loaded);

        var changed = WithFlag(MethodAttributes.Virtual);
        var thrown = Assert.ThrowsExactly<System.Reflection.TargetInvocationException>(() => Call(changed));
        Assert.IsInstanceOfType<TypeLoadException>(thrown.InnerException, "The rule is false for the changed DLL.");
        IsRefused(fixture, await fixture.RunAsync("verify", fixture.NewOut("changed"), "--format", "msbuild", "--assembly", "Shop=" + fixture.WithImage(changed)),
            "Shop::Slow needs Box, whose Unused is virtual and also static or native in the assembly, as no compiler writes it");

        byte[] WithFlag(MethodAttributes flag)
        {
            using var pe = new PEReader(new MemoryStream(image, writable: false));
            var md = pe.GetMetadataReader();
            var row = MetadataTokens.GetRowNumber(md.MethodDefinitions.Single(m => md.StringComparer.Equals(md.GetMethodDefinition(m).Name, "Unused")));
            // The flags stand behind the address and the flags of the implementation (ECMA-335 II.22.26).
            var at = pe.PEHeaders.MetadataStartOffset + md.GetTableMetadataOffset(TableIndex.MethodDef) + (row - 1) * md.GetTableRowSize(TableIndex.MethodDef) + 6;
            var result = (byte[])image.Clone();
            BitConverter.GetBytes((ushort)(BitConverter.ToUInt16(image, at) | (int)flag)).CopyTo(result, at);
            return result;
        }
    }

    /// <summary>
    /// The DLL names a class of its own that a later version of the library keeps from loading: the example of issue 295, its neighbours, and next to each one another version with which the class loads. A new object of a class of the DLL that derives from one of the
    /// library is outside the profile, a static method of it is not. Three methods by what keeps the class from loading, so that they can run in different processes.
    /// </summary>
    // issue 450
    [TestMethod]
    [DataRow("new K().ToString()", "public class K : IGo { public int Go() => 1; }", "public interface IGo { int Go(); }", "public interface IGo { int Go(); int More() => 1; }", "public interface IGo { int Go(); int More(); }",
        "K, which has no code for Domain.IGo::More in Domain.dll", DisplayName = "an interface with one more method")]
    [DataRow("K.Text()", "public class K : Go { public static string Text() => \"\"; }", "public abstract class Go { }", "public abstract class Go { public virtual int More() => 1; }", "public abstract class Go { public abstract int More(); }",
        "K, which has no code for Domain.Go::More in Domain.dll", DisplayName = "an abstract class with one more method")]
    [DataRow("K.Text()", "public class K : Go { public override int Of() => 1; public static string Text() => \"\"; }", "public class Up { public virtual int Of() => 1; } public class Go : Up { }", "public class Up { public virtual int Of() => 1; } public class Go : Up { public override int Of() => 1; }", "public class Up { public virtual int Of() => 1; } public class Go : Up { public sealed override int Of() => 1; }",
        "K, which overrides Domain.Go::Of, sealed in Domain.dll", DisplayName = "a method that is sealed now")]
    [DataRow("K.Text()", "public class K : Go<string> { protected override int Of(string a) => 1; public static string Text() => \"\"; }", "public class Go<T> { protected virtual int Of(T a) => 1; }", "public class Go<T> { public virtual int Of(string a) => 2; protected virtual int Of(T a) => 1; }", "public class Go<T> { protected virtual int Of(T a) => 1; public virtual int Of(string a) => 2; }",
        "K, which overrides Domain.Go`1::Of in Domain.dll without the access for that", DisplayName = "two methods that the type argument gives the same signature, the last one public")]
    [DataRow("K.Text()", "public class K : Go<string> { public override int Of(string a) => 1; public static string Text() => \"\"; }", "public abstract class Go<T> { public abstract int Of(T a); }", "public abstract class Go<T> { public virtual int Of(string a) => 2; public abstract int Of(T a); }", "public abstract class Go<T> { public abstract int Of(T a); public virtual int Of(string a) => 2; }",
        "K, which has no code for Domain.Go`1::Of in Domain.dll", DisplayName = "two methods that the type argument gives the same signature, the first one without a body")]
    public Task TypeThatALaterVersionOfALibraryKeepsFromLoadingByAMemberIsRefused(string message, string type, string before, string neighbour, string after, string reason, string? between = null)
        => RefusedInALaterVersionAsync(message, type, before, neighbour, after, reason, between);

    [TestMethod]
    [DataRow("K.Text()", "public class K : Go<string> { public static string Text() => \"\"; }", "public class Go<T> { }", "public class Go<T> where T : class { }", "public class Go<T> where T : struct { }",
        "Domain.Go`1, whose type parameter T does not take System.String in Domain.dll", DisplayName = "a constraint in the library")]
    [DataRow("K.Text()", "public class Only<T> where T : IGo { } public class K : Only<Go> { public static string Text() => \"\"; }", "public interface IGo { } public class Go : IGo { }", "public interface IGo { } public class Up : IGo { } public class Go : Up { }", "public interface IGo { } public class Go { }",
        "Only`1, whose type parameter T does not take Domain.Go in the assembly", DisplayName = "a constraint in the assembly")]
    [DataRow("K.Text()", "public class K : Middle.Has { public static string Text() => \"\"; }", "public struct Go { public int N; }", "public readonly struct Go { }", "public ref struct Go { public int N; }",
        "Domain.Go[], an array of Domain.Go, which is a ref struct in Domain.dll", "public class Has : System.Collections.Generic.List<Domain.Go[]> { }", DisplayName = "an array of a ref struct in another library")]
    [DataRow("new System.Collections.Generic.List<Middle.IHas>().ToString()", "", "public interface IGo { }", "public interface IGo { int More() => 1; }", "public abstract class IGo { }",
        "Middle.IHas, which implements Domain.IGo, no interface or one of too many", "public interface IHas : Domain.IGo { }", DisplayName = "an interface of another library whose base interface is a class now")]
    [DataRow("K.Text()", "public class Both<T> : IGo<T>, IUp<string> { } public class K : Both<string> { public static string Text() => \"\"; }", "public interface IUp<T> { } public interface IGo<T> { }", "public interface IUp<T> { } public interface IGo<T> : IUp<int> { }", "public interface IUp<T> { } public interface IGo<T> : IUp<T> { }",
        "Both`1, which implements Domain.IUp`1 twice with these type arguments", DisplayName = "two interfaces that the type argument makes the same")]
    public Task TypeThatALaterVersionOfALibraryKeepsFromLoadingByATypeArgumentOrAnInterfaceIsRefused(string message, string type, string before, string neighbour, string after, string reason, string? between = null)
        => RefusedInALaterVersionAsync(message, type, before, neighbour, after, reason, between);

    [TestMethod]
    [DataRow("K.Text()", "public class K : Middle.Has { public static string Text() => \"\"; }", "public struct Go { public int N; }", "public readonly struct Go { }", "public ref struct Go { public int N; }",
        "Middle.Has, whose field Of holds Domain.Go, a ref struct in Domain.dll", "public class Has { public Domain.Go Of; }", DisplayName = "a ref struct in a field of another library")]
    [DataRow("K.Text()", "public class K { public Go A; public static string Text() => \"\"; }", "public struct Go { public int N; }", "public struct Go { public System.Collections.Immutable.ImmutableArray<Go> N; }", "public struct Go { public System.Collections.Immutable.ImmutableArray<(string, Go)> N; }",
        "Domain.Go, which holds itself in a field of System.ValueTuple`2 in .NET", DisplayName = "a struct in a tuple in an array of itself")]
    [DataRow("K.Text()", "public class K : Go { public static string Text() => \"\"; }", "public class Go { }", "public class Go { static Go() => throw new System.InvalidOperationException(); }", "public class Go { [System.Runtime.CompilerServices.ModuleInitializer] internal static void First() => throw new System.InvalidOperationException(); }",
        "Domain.Go in Domain.dll, which has a module initializer; it can run before the method and throw", DisplayName = "a module initializer that throws")]
    [DataRow("K.Text()", "public class K : System.Collections.Generic.List<Go[]> { public static string Text() => \"\"; }", "public struct Go { public int N; }", "[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, Size = 30000)] public struct Go { public int N; }",
        "[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, Size = 70000)] public struct Go { public int N; }", "Domain.Go, which may be too large to load", DisplayName = "an array with entries that are too large")]
    [DataRow("K.Text()", "public class K { public Go A; public static string Text() => \"\"; }", "public struct Go { public int N; }",
        "[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit)] public struct Go { [System.Runtime.InteropServices.FieldOffset(0)] public string S; [System.Runtime.InteropServices.FieldOffset(8)] public int N; }",
        "[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit)] public struct Go { [System.Runtime.InteropServices.FieldOffset(0)] public string S; [System.Runtime.InteropServices.FieldOffset(4)] public int N; }",
        "Domain.Go, whose fields lie on an object or beside its place in Domain.dll", DisplayName = "a number on the bytes of an object")]
    public Task TypeThatALaterVersionOfALibraryKeepsFromLoadingByItsLayoutOrItsModuleIsRefused(string message, string type, string before, string neighbour, string after, string reason, string? between = null)
        => RefusedInALaterVersionAsync(message, type, before, neighbour, after, reason, between);

    private static async Task RefusedInALaterVersionAsync(string message, string type, string before, string neighbour, string after, string reason, string? between)
    {
        var domain = Fixture.Create("Domain", "namespace Domain; " + before);
        var fixture = Fixture.Create("Shop", Rule(message, "using Domain;") + $"\n{type}\n");
        AddReference(fixture, domain);
        if (between is not null)
        {
            // Another library, compiled against the first version. It stays as it is.
            var other = Fixture.Create("Middle", "namespace Middle; " + between);
            AddReference(other, domain);
            AddReference(fixture, other);
        }

        var outDir = fixture.NewOut();
        var compiled = await fixture.RunAsync("verify", outDir);
        Assert.AreEqual(ExitCodes.Fulfilled, compiled.ExitCode, compiled.ToString());
        var image = File.ReadAllBytes(fixture.AssemblyPath);
        var library = Path.Combine(Path.GetDirectoryName(fixture.AssemblyPath)!, "Domain.dll");
        var middle = between is null ? null : File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(fixture.AssemblyPath)!, "Middle.dll"));
        Assert.AreEqual(true, Call(image, File.ReadAllBytes(library), middle));

        WriteLibrary(library, "namespace Domain; " + neighbour);
        Assert.AreEqual(true, Call(image, File.ReadAllBytes(library), middle));
        var loaded = await fixture.RunAsync("verify", fixture.NewOut("neighbour"), "--assembly", "Shop=" + fixture.AssemblyPath);
        Assert.AreEqual(ExitCodes.Fulfilled, loaded.ExitCode, "Neighbouring case: " + loaded);

        WriteLibrary(library, "namespace Domain; " + after);
        var thrown = Assert.ThrowsExactly<System.Reflection.TargetInvocationException>(() => Call(image, File.ReadAllBytes(library), middle));
        Assert.AreEqual(after.Contains("ModuleInitializer", StringComparison.Ordinal) ? typeof(TypeInitializationException) : typeof(TypeLoadException), thrown.InnerException!.GetType(), "The rule is false with the later version.");
        Assert.AreEqual(ExitCodes.TechnicalError, (await fixture.RunAsync("check", outDir)).ExitCode, "The proof from before.");
        IsRefused(fixture, await fixture.RunAsync("verify", fixture.NewOut("later"), "--format", "msbuild", "--assembly", "Shop=" + fixture.AssemblyPath), "Shop::Slow needs " + reason);
    }
}
