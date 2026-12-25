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

    private static object? Call(byte[] image, byte[]? library = null)
    {
        var context = new AssemblyLoadContext("referenced members", isCollectible: false);
        context.Resolving += (c, name) => library is not null && name.Name == "Domain" ? c.LoadFromStream(new MemoryStream(library)) : null;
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
}
