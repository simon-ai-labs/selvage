namespace Selvage.E2E.Tests;

/// <summary>
/// The metadata keeps the namespace and the name of a type apart, and Selvage once joined them before it compared (issue 292). Here only the names of one type in the DLL are changed, as no compiler writes them.
/// </summary>
[TestClass]
public sealed class TypeNameTests
{
    /// <summary>Each rule comes to its helper for one number, which the search does not find; so the runtime looks for the type only there.</summary>
    private static readonly string Source = """
        using System;
        using System.Numerics;
        using System.Runtime.CompilerServices;
        using Selvage;
        namespace Alike;
        public static class Rules
        {
            [Verify]
            public static bool Thrown(int n)
            {
                Spec.Requires(n >= 0);
                Spec.Ensures((bool r) => r);
                return unchecked(n * 7) != 864197523 || OfThrown(n);
            }

            [Verify]
            public static bool Big(int n)
            {
                Spec.Requires(n >= 0);
                Spec.Ensures((bool r) => r);
                return unchecked(n * 7) != 864197523 || OfBig(n);
            }

            [Verify]
            public static bool Locked(int n)
            {
                Spec.Requires(n >= 0);
                Spec.Ensures((bool r) => r);
                return unchecked(n * 7) != 864197523 || OfLocked(new Leaf());
            }

            [Verify]
            public static bool Signed(int n)
            {
                Spec.Requires(n >= 0);
                Spec.Ensures((bool r) => r);
                return unchecked(n * 7) != 864197523 || OfSigned(null, null);
            }

            [Verify]
            public static int Called(int n)
            {
                Spec.Ensures((int r) => r == (n == 123456789 ? 2 : 0));
                return n == 123456789 ? OfCalled(new Leaf()) : 0;
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            private static bool OfThrown(int n) { if (n < 0) throw new ArgumentException("n"); return true; }

            [MethodImpl(MethodImplOptions.NoInlining)]
            private static bool OfBig(int n) { BigInteger big = n; return big >= 0; }

            [MethodImpl(MethodImplOptions.NoInlining)]
            private static bool OfLocked(object o) { lock (o) { return true; } }

            [MethodImpl(MethodImplOptions.NoInlining)]
            private static bool OfSigned(Version? a, TimeZoneInfo.AdjustmentRule? b) => true;

            [MethodImpl(MethodImplOptions.NoInlining)]
            private static int OfCalled(Base b) => b.Go(null);
        }
        public sealed class One { }
        public sealed class Two { }
        public interface IIdle { }
        public class Base { public virtual int Go(One? o) => 0; }
        public class Mid : Base { public virtual int Go(Two? o) => 1; }
        public class Leaf : Mid { public override int Go(One? o) => 2; }
        """ + "\n" + TypeNames.Spare("System", "System.ArgumentException", "Numerics.BigInteger", "Threading.Monitor", "System.Version", "TimeZoneInfo/AdjustmentRule", "Alike.One") + "\n";

    [TestMethod]
    public async Task TypeThatReadsLikeAnotherOneIsUnsupportedAndNeverProven()
    {
        var fixture = Fixture.Create("Alike", Source);
        var proven = await fixture.RunAsync("verify", fixture.NewOut("proven"));
        Assert.AreEqual(0, proven.ExitCode, "Neighbouring case, the DLL of the compiler: " + proven);
        var image = await File.ReadAllBytesAsync(fixture.AssemblyPath);

        await Reference("Thrown", "ArgumentException", "", "System.ArgumentException");
        await Reference("Big", "BigInteger", "System", "Numerics.BigInteger");
        await Reference("Locked", "Monitor", "System", "Threading.Monitor");
        await Refused("alike", TypeNames.RenameDefinition(image, "IIdle", "", "Alike.One"), "The assembly has two types whose namespace and name read Alike.One.");

        // In the signature of a method the name shows before anything is extracted: no source file declares such a method.
        await Unknown("Signed", TypeNames.RenameReference(image, "Version", "", "System.Version"), "'System.Boolean Alike.Rules::OfSigned(System\\.Version,System.TimeZoneInfo/AdjustmentRule)'");
        await Unknown("Signed", TypeNames.RenameReference(image, "AdjustmentRule", "System", "TimeZoneInfo/AdjustmentRule"), "'System.Boolean Alike.Rules::OfSigned(System.Version,System.TimeZoneInfo\\/AdjustmentRule)'");
        // Mid has another method Go for the runtime, whatever the names of the two types are. Read alike, it would hide the one of Base from Leaf, and the call would return 0.
        await Unknown("Called", TypeNames.RenameDefinition(image, "Two", "", "Alike.One"), "'System.Int32 Alike.Mid::Go(Alike\\.One)'");

        async Task Unknown(string rule, byte[] changed, string method)
        {
            if (rule == "Called")
            {
                Assert.AreEqual(2, Run(changed, rule));
            }
            else
            {
                Assert.ThrowsExactly<TypeLoadException>(() => Run(changed, rule), method);
            }

            var dll = Path.Combine(E2E.NewDirectory("alike"), "Alike.dll");
            await File.WriteAllBytesAsync(dll, changed);
            var run = await fixture.RunAsync("verify", fixture.NewOut(), "--format", "msbuild", "--assembly", "Alike=" + dll);
            Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
            StringAssert.Contains(run.ToString(), $"SEL4019: '{dll}' contains the method {method}, which no known source file declares");
        }

        async Task Reference(string rule, string old, string space, string name)
        {
            var changed = TypeNames.RenameReference(image, old, space, name);
            Assert.ThrowsExactly<TypeLoadException>(() => Run(changed, rule), name);
            await Refused(rule, changed, $"The assembly refers to a type with the name '{name}' and the namespace '{space}'.");
        }

        async Task Refused(string name, byte[] changed, string reason)
        {
            var dll = Path.Combine(E2E.NewDirectory("alike"), "Alike.dll");
            await File.WriteAllBytesAsync(dll, changed);
            var outDir = fixture.NewOut();
            var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild", "--assembly", "Alike=" + dll);

            Assert.AreEqual(ExitCodes.Open, run.ExitCode, name + ": " + run);
            var results = E2E.ReadResult(outDir).Results;
            Assert.HasCount(5, results);
            Assert.IsTrue(results.All(r => r.Status == ResultStatus.Unsupported), run.ToString());
            var lines = run.Out.Split('\n').Where(l => l.Contains("SEL1101", StringComparison.Ordinal)).ToList();
            Assert.HasCount(5, lines, run.ToString());
            foreach (var place in new[] { "(9,24)", "(17,24)", "(25,24)", "(33,24)", "(41,23)" })
            {
                StringAssert.Contains(lines.Single(l => l.StartsWith(fixture.SourcePath + place, StringComparison.Ordinal)), reason);
            }
        }
    }

    /// <summary>
    /// Names that read alike although the runtime tells them apart. It compares the bytes, and in a text each byte that is no UTF-8 is U+FFFD: <c>Mid</c> has a method of its own, but it read like an override that hides the one of
    /// <c>Base</c> from <c>Leaf</c>, and the rule that the call returns 0 was proven. And <c>    8</c> in <c>System</c> counted as the type with the number 8, <c>Int32</c>.
    /// </summary>
    [TestMethod]
    public async Task NameThatOnlyReadsLikeAnotherOneIsUnsupportedAndNeverProven()
    {
        var library = Fixture.Create("Kinds", "namespace Kinds; public class KindA { } public class KindB { }");
        var fixture = Fixture.Create("Alike", """
            using System.Runtime.CompilerServices;
            using Selvage;
            using Kinds;
            namespace Alike;
            public static class Rules
            {
                [Verify]
                public static int Called(int n)
                {
                    Spec.Ensures((int r) => r == 0);
                    return unchecked(n * 7) == 864197523 ? Helper.Of(new Leaf()) : 0;
                }

                [Verify]
                public static int Named(int n)
                {
                    Spec.Ensures((int r) => r == 0);
                    return unchecked(n * 7) == 864197523 ? Helper.Other(new Leaf()) : 0;
                }

                [Verify]
                public static bool Filled(int n)
                {
                    Spec.Requires(n >= 0);
                    Spec.Ensures((bool r) => r);
                    return unchecked(n * 7) != 864197523 || Helper.Fill();
                }
            }
            public static class Helper
            {
                [MethodImpl(MethodImplOptions.NoInlining)]
                public static int Of(Base b) => b.Go(null);

                [MethodImpl(MethodImplOptions.NoInlining)]
                public static int Other(Base b) => b.RunA(null);

                [MethodImpl(MethodImplOptions.NoInlining)]
                public static bool Fill() { int[] a = new int[3]; a[1] = 4; return a[1] == 4; }
            }
            public class Base { public virtual int Go(KindA? o) => 0; public virtual int RunA(object? o) => 0; }
            public class Mid : Base { public virtual int Go(KindB? o) => 0; public virtual int RunB(object? o) => 0; }
            public sealed class Leaf : Mid { public override int Go(KindA? o) => 2; public override int RunA(object? o) => 2; }
            """ + "\n" + TypeNames.Spare("System", "    8", "Alike", "<Base", "<Mid", "<Leaf", "<Helper") + "\n");
        File.WriteAllText(fixture.ProjectPath, File.ReadAllText(fixture.ProjectPath).Replace("<ItemGroup>", $"<ItemGroup><ProjectReference Include=\"{library.ProjectPath}\" />", StringComparison.Ordinal));
        var outDir = fixture.NewOut("refuted");
        var refuted = await fixture.RunAsync("verify", outDir, "--format", "msbuild");
        Assert.AreEqual(ExitCodes.Refuted, refuted.ExitCode, "Neighbouring case, the DLL of the compiler: " + refuted);
        CollectionAssert.AreEquivalent(new[] { ResultStatus.Refuted, ResultStatus.Refuted, ResultStatus.Proven }, E2E.ReadResult(outDir).Results.Select(r => r.Status).ToList(), refuted.ToString());
        StringAssert.Contains(refuted.Out, "n = 123456789");

        // No source file has a method of these types, and for a class with < in its name, as the compiler writes them, none is asked for.
        var image = new[] { "Base", "Mid", "Leaf", "Helper" }.Aggregate(await File.ReadAllBytesAsync(fixture.AssemblyPath), (changed, type) => TypeNames.RenameDefinition(changed, type, "Alike", "<" + type));
        var kinds = await File.ReadAllBytesAsync(Path.Combine(Path.GetDirectoryName(fixture.AssemblyPath)!, "Kinds.dll"));

        // Which of the two methods are the same is a question of their names alone, and for the other two of the types in the signature.
        var methods = TypeNames.WithBytes(TypeNames.WithBytes(image, "RunA", [.. "Ru"u8, 0xFE, .. "A"u8]), "RunB", [.. "Ru"u8, 0xFF, .. "A"u8]);
        Assert.AreEqual(2, Run(methods, "Named", kinds));
        await Refused("methods", methods, kinds, "The assembly has the name 'Ru\uFFFDA' in its metadata.");

        static byte[] Kinds(byte[] dll) => TypeNames.WithBytes(TypeNames.WithBytes(dll, "KindA", [.. "Kin"u8, 0xFE, .. "A"u8]), "KindB", [.. "Kin"u8, 0xFF, .. "A"u8]);
        Assert.AreEqual(2, Run(Kinds(image), "Called", Kinds(kinds)));
        await Refused("types", Kinds(image), Kinds(kinds), "The assembly has the name 'Kin\uFFFDA' in its metadata.");

        var number = TypeNames.RenameReference(image, "Int32", "System", "    8");
        Assert.ThrowsExactly<TypeLoadException>(() => Run(number, "Filled", kinds));
        await Refused("number", number, kinds, "Alike.<Helper::Fill creates an array of System.    8 (IL offset 1)", only: "(22,24)");

        async Task Refused(string name, byte[] changed, byte[] neighbour, string reason, string? only = null)
        {
            var dll = Path.Combine(E2E.NewDirectory("alike"), "Alike.dll");
            await File.WriteAllBytesAsync(dll, changed);
            await File.WriteAllBytesAsync(Path.Combine(Path.GetDirectoryName(dll)!, "Kinds.dll"), neighbour);
            var run = await fixture.RunAsync("verify", fixture.NewOut(), "--format", "msbuild", "--assembly", "Alike=" + dll);

            // In the last DLL the other rules are as wrong as before.
            Assert.AreEqual(only is null ? ExitCodes.Open : ExitCodes.Refuted, run.ExitCode, name + ": " + run);
            var lines = run.Out.Split('\n').Where(l => l.Contains("SEL1101", StringComparison.Ordinal)).ToList();
            var places = only is null ? new[] { "(8,23)", "(15,23)", "(22,24)" } : [only];
            Assert.HasCount(places.Length, lines, run.ToString());
            foreach (var place in places)
            {
                StringAssert.Contains(lines.Single(l => l.StartsWith(fixture.SourcePath + place, StringComparison.Ordinal)), reason);
            }
        }
    }

    /// <summary>
    /// The runtime does join the two for an attribute that it knows. Compared one by one, the mark of a field that every thread has for itself was not seen, and the rule was proven.
    /// </summary>
    [TestMethod]
    public async Task AttributeCountsWhereverItsNameIsSplit()
    {
        var fixture = Fixture.Create("Marks", """
            using System;
            using Selvage;
            namespace Marks
            {
                public static class Rules
                {
                    [Verify]
                    public static int Read(int n)
                    {
                        Spec.Ensures((int r) => r == 7);
                        return Held.Seven;
                    }
                }
                public static class Held { [Own.Mark] public static readonly int Seven = 7; }
            }
            namespace Own { [AttributeUsage(AttributeTargets.All)] public class MarkAttribute : Attribute { } }
            """ + "\n" + TypeNames.Spare("System.ThreadStaticAttribute") + "\n");
        var proven = await fixture.RunAsync("verify", fixture.NewOut("proven"));
        Assert.AreEqual(0, proven.ExitCode, "Neighbouring case, an attribute without a meaning: " + proven);

        var changed = TypeNames.RenameDefinition(await File.ReadAllBytesAsync(fixture.AssemblyPath), "MarkAttribute", "", "System.ThreadStaticAttribute");
        var read = E2E.NewLoadContext("Marks").LoadFromStream(new MemoryStream(changed)).GetType("Marks.Rules", throwOnError: true)!.GetMethod("Read")!.CreateDelegate<Func<int, int>>();
        Assert.AreEqual(7, read(0), "The first thread has run the static constructor.");
        var other = 7;
        var thread = new Thread(() => other = read(0));
        thread.Start();
        thread.Join();
        Assert.AreEqual(0, other);

        var dll = Path.Combine(E2E.NewDirectory("marks"), "Marks.dll");
        await File.WriteAllBytesAsync(dll, changed);
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild", "--assembly", "Marks=" + dll);
        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        Assert.IsTrue(E2E.ReadResult(outDir).Results is [{ Status: ResultStatus.Unsupported }], run.ToString());
        var line = run.Out.Split('\n').Single(l => l.StartsWith(fixture.SourcePath + "(8,27)", StringComparison.Ordinal));
        StringAssert.Contains(line, "SEL1101");
        StringAssert.Contains(line, "every thread has it for itself");
    }

    private static object? Run(byte[] image, string rule, byte[]? library = null)
    {
        var context = E2E.NewLoadContext("Alike");
        if (library is not null)
        {
            context.LoadFromStream(new MemoryStream(library));
        }

        return context.LoadFromStream(new MemoryStream(image)).GetType("Alike.Rules", throwOnError: true)!.GetMethod(rule)!.CreateDelegate(rule is "Called" or "Named" ? typeof(Func<int, int>) : typeof(Func<int, bool>)) switch
        {
            Func<int, int> number => number(123456789),
            Func<int, bool> flag => flag(123456789),
            _ => null,
        };
    }
}
