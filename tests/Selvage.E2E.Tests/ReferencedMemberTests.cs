using System.Runtime.Loader;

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
        var changed = Path.Combine(E2E.NewDirectory("trimmed"), "Trimmed.dll");
        File.WriteAllBytes(changed, image);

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

        var later = Fixture.Create("Domain", text.Replace("Of(int n)", "Of(long n)", StringComparison.Ordinal));
        var built = await BuildTests.BuildAsync(later, "-c", "Release");
        Assert.AreEqual(0, built.ExitCode, built.StandardOutput);
        File.Copy(later.AssemblyPath, neighbour, overwrite: true);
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

        var later = Fixture.Create("Domain", "namespace Domain; " + after);
        var built = await BuildTests.BuildAsync(later, "-c", "Release");
        Assert.AreEqual(0, built.ExitCode, built.StandardOutput);
        File.Copy(later.AssemblyPath, neighbour, overwrite: true);
        var thrown = Assert.ThrowsExactly<System.Reflection.TargetInvocationException>(() => Call(image, File.ReadAllBytes(neighbour)));
        Assert.IsInstanceOfType(thrown.InnerException, exception, "The rule is false with the later version.");

        Assert.AreEqual(ExitCodes.TechnicalError, (await fixture.RunAsync("check", outDir)).ExitCode, "The proof from before.");
        IsRefused(fixture, await fixture.RunAsync("verify", fixture.NewOut("later"), "--format", "msbuild", "--assembly", "Shop=" + fixture.AssemblyPath), reason);
    }

    /// <summary>
    /// The DLL names a class of its own that a later version of the library keeps from loading: the example of issue 295, its neighbours, and next to each one another version with which the class loads. A new object of a class of the DLL that derives from one of the
    /// library is outside the profile, a static method of it is not.
    /// </summary>
    [TestMethod]
    [DataRow("new K().ToString()", "public class K : IGo { public int Go() => 1; }", "public interface IGo { int Go(); }", "public interface IGo { int Go(); int More() => 1; }", "public interface IGo { int Go(); int More(); }",
        "K, which has no code for Domain.IGo::More in Domain.dll", DisplayName = "an interface with one more method")]
    [DataRow("K.Text()", "public class K : Go { public static string Text() => \"\"; }", "public abstract class Go { }", "public abstract class Go { public virtual int More() => 1; }", "public abstract class Go { public abstract int More(); }",
        "K, which has no code for Domain.Go::More in Domain.dll", DisplayName = "an abstract class with one more method")]
    [DataRow("K.Text()", "public class K : Go { public override int Of() => 1; public static string Text() => \"\"; }", "public class Up { public virtual int Of() => 1; } public class Go : Up { }", "public class Up { public virtual int Of() => 1; } public class Go : Up { public override int Of() => 1; }", "public class Up { public virtual int Of() => 1; } public class Go : Up { public sealed override int Of() => 1; }",
        "K, which overrides Domain.Go::Of, sealed in Domain.dll", DisplayName = "a method that is sealed now")]
    [DataRow("K.Text()", "public class K : Go<string> { public static string Text() => \"\"; }", "public class Go<T> { }", "public class Go<T> where T : class { }", "public class Go<T> where T : struct { }",
        "Domain.Go`1, whose type parameter T does not take System.String in Domain.dll", DisplayName = "a constraint in the library")]
    [DataRow("K.Text()", "public class Only<T> where T : IGo { } public class K : Only<Go> { public static string Text() => \"\"; }", "public interface IGo { } public class Go : IGo { }", "public interface IGo { } public class Up : IGo { } public class Go : Up { }", "public interface IGo { } public class Go { }",
        "Only`1, whose type parameter T does not take Domain.Go in the assembly", DisplayName = "a constraint in the assembly")]
    [DataRow("K.Text()", "public class K : Go<string> { protected override int Of(string a) => 1; public static string Text() => \"\"; }", "public class Go<T> { protected virtual int Of(T a) => 1; }", "public class Go<T> { public virtual int Of(string a) => 2; protected virtual int Of(T a) => 1; }", "public class Go<T> { protected virtual int Of(T a) => 1; public virtual int Of(string a) => 2; }",
        "K, which overrides Domain.Go`1::Of in Domain.dll without the access for that", DisplayName = "two methods that the type argument gives the same signature, the last one public")]
    [DataRow("K.Text()", "public class K : Go<string> { public override int Of(string a) => 1; public static string Text() => \"\"; }", "public abstract class Go<T> { public abstract int Of(T a); }", "public abstract class Go<T> { public virtual int Of(string a) => 2; public abstract int Of(T a); }", "public abstract class Go<T> { public abstract int Of(T a); public virtual int Of(string a) => 2; }",
        "K, which has no code for Domain.Go`1::Of in Domain.dll", DisplayName = "two methods that the type argument gives the same signature, the first one without a body")]
    [DataRow("K.Text()", "public class K : Middle.Has { public static string Text() => \"\"; }", "public struct Go { public int N; }", "public readonly struct Go { }", "public ref struct Go { public int N; }",
        "Middle.Has, whose field Of holds Domain.Go, a ref struct in Domain.dll", "public class Has { public Domain.Go Of; }", DisplayName = "a ref struct in a field of another library")]
    [DataRow("K.Text()", "public class K : Middle.Has { public static string Text() => \"\"; }", "public struct Go { public int N; }", "public readonly struct Go { }", "public ref struct Go { public int N; }",
        "Domain.Go[], an array of Domain.Go, which is a ref struct in Domain.dll", "public class Has : System.Collections.Generic.List<Domain.Go[]> { }", DisplayName = "an array of a ref struct in another library")]
    public async Task TypeThatALaterVersionOfALibraryKeepsFromLoadingIsRefused(string message, string type, string before, string neighbour, string after, string reason, string? between = null)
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

        await ReplaceAsync(neighbour);
        Assert.AreEqual(true, Call(image, File.ReadAllBytes(library), middle));
        var loaded = await fixture.RunAsync("verify", fixture.NewOut("neighbour"), "--assembly", "Shop=" + fixture.AssemblyPath);
        Assert.AreEqual(ExitCodes.Fulfilled, loaded.ExitCode, "Neighbouring case: " + loaded);

        await ReplaceAsync(after);
        var thrown = Assert.ThrowsExactly<System.Reflection.TargetInvocationException>(() => Call(image, File.ReadAllBytes(library), middle));
        Assert.IsInstanceOfType<TypeLoadException>(thrown.InnerException, "The rule is false with the later version.");
        Assert.AreEqual(ExitCodes.TechnicalError, (await fixture.RunAsync("check", outDir)).ExitCode, "The proof from before.");
        IsRefused(fixture, await fixture.RunAsync("verify", fixture.NewOut("later"), "--format", "msbuild", "--assembly", "Shop=" + fixture.AssemblyPath), "Shop::Slow needs " + reason);

        static void AddReference(Fixture from, Fixture to)
            => File.WriteAllText(from.ProjectPath, File.ReadAllText(from.ProjectPath).Replace("<ItemGroup>", $"<ItemGroup><ProjectReference Include=\"{to.ProjectPath}\" />", StringComparison.Ordinal));

        async Task ReplaceAsync(string source)
        {
            var later = Fixture.Create("Domain", "namespace Domain; " + source);
            var built = await BuildTests.BuildAsync(later, "-c", "Release");
            Assert.AreEqual(0, built.ExitCode, built.StandardOutput);
            File.Copy(later.AssemblyPath, library, overwrite: true);
        }
    }
}
