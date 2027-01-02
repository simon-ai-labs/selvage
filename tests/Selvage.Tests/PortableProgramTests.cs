using System.Buffers.Binary;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Selvage.Backend.Lean;

namespace Selvage.Tests;

// issue 200
/// <summary>The program without the tokens of its DLL. That Lean takes it for the program in the bytes is shown with the real prover (<c>ReuseTests</c>).</summary>
[TestClass]
public sealed class PortableProgramTests
{
    private const string Types = """
        public class Cell { public int A; public virtual int Kind() => 1; }
        public class Sub : Cell { public override int Kind() => 2; }
        public struct Pair { public int X; public int Y; }

        """;

    private const string Front = "public static class Added { public static int Count; public static int One() => 1; public static string Name() => \"in front\"; public static Exception E() => new InvalidCastException(); }\n";

    private static ProgramImage Extract(string members, string front = "")
    {
        var image = TestAssemblies.Compile("Portable", $"using System;\n{front}{Types}public static class T {{ {members} }}\n");
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        var token = MetadataTokens.GetToken(md.TypeDefinitions.Select(md.GetTypeDefinition).Single(t => md.GetString(t.Name) == "T").GetMethods().Single(m => md.GetString(md.GetMethodDefinition(m).Name) == "M"));
        var extraction = ProgramExtractor.Extract(image, token, [], texts: IrText.Number);
        Expect.Accepted(extraction.Unsupported);
        return extraction.Image!;
    }

    [TestMethod]
    [DataRow("static int Two(int a) => a + a; public static int M(int a) => Two(a);", DisplayName = "call")]
    [DataRow("public static int M(Cell c, int a) { var d = new Sub(); d.A = a; Cell e = d; return e.Kind() + c.A; }", DisplayName = "object, field and virtual call")]
    [DataRow("public static int M(int a) { Func<int> f = () => 3; return a > 0 ? f() : 0; }", DisplayName = "delegate")]
    [DataRow("public static int M(int a) { try { return checked(a + 1); } catch (OverflowException) { return 0; } }", DisplayName = "catch in a short table")]
    [DataRow("public static bool M(string a) => a == \"x\" || a == \"y\";", DisplayName = "literals")]
    [DataRow("public static int M(int a) { Pair p = default; return p.X + a; }", DisplayName = "zeros of a struct")]
    [DataRow("public static int M(int a) { var x = new int[2]; x[0] = a; return x[0]; }", DisplayName = "array")]
    [DataRow("static int s = 1; static readonly Cell F = new Cell(); public static Cell M(int a) => F;", DisplayName = "static field")]
    public void MethodThatMovedIsTheSameProgram(string members)
    {
        var (before, after) = (Extract(members), Extract(members, Front));
        Assert.AreNotEqual(ProgramText.Token(before.Entry), ProgramText.Token(after.Entry));
        Assert.Contains(m => !m.First.Body.SequenceEqual(m.Second.Body), before.Methods.Zip(after.Methods), "The bytes name what moved.");
        var (first, second) = (PortableProgram.Of(before)!, PortableProgram.Of(after)!);
        var text = ProgramText.Section(first);
        Assert.AreEqual(text, ProgramText.Section(second));
        Assert.DoesNotContain("signature", text);
        Assert.DoesNotContain("--", string.Join('\n', text.Split('\n').Where(l => !l.StartsWith("-- System", StringComparison.Ordinal) && !l.StartsWith("/--", StringComparison.Ordinal))), "The names of the DLL are not in it.");
        Assert.AreEqual(before.Methods.Sum(m => m.Body.Length), first.Image.Methods.Sum(m => m.Body.Length));
    }

    [TestMethod]
    public void ExchangesLeadFromEveryNumberOfTheDllToTheOneHere()
    {
        var image = Extract("static int Two(int a) => a + a; static int One(int a) => a; public static int M(Cell c, int a) => One(a) + Two(a) + c.A;", Front);
        var (portable, labels) = (PortableProgram.Of(image)!, new TokenLabels(image));
        var exchanges = portable.Exchanges(labels);
        int Through(int token) => exchanges.Aggregate(token, (t, e) => t == e.From ? e.To : t == e.To ? e.From : t);
        var tokens = image.Methods.Select(m => m.Token).Concat(image.Fields.Select(f => f.Token)).Concat(image.Classes.Select(c => c.Token)).ToList();
        Assert.IsGreaterThan(5, tokens.Count);
        foreach (var token in tokens)
        {
            Assert.AreEqual(portable.Of(token), Through(labels.Of(token)));
            Assert.AreEqual(token >> 24, portable.Of(token) >> 24, "The number keeps the table.");
        }

        Assert.HasCount(tokens.Count, tokens.Select(portable.Of).Distinct().ToList());
        Assert.AreEqual(0x06000001, portable.Of(image.Entry));
        Assert.AreEqual(ProgramText.Token(0x06000001), portable.Text(image.Entry));
        Assert.AreEqual(0, Through(0));
    }

    [TestMethod]
    public void NumbersThatStandWhereOthersBelongAreExchangedOneAfterTheOther()
    {
        // The callees stand in front of the method, so the first numbers belong to other methods.
        var image = Extract("static int A(int a) => a; static int B(int a) => A(a); public static int M(int a) => B(a);");
        var portable = PortableProgram.Of(image)!;
        var exchanges = portable.Exchanges(new TokenLabels(image));
        Assert.HasCount(image.Methods.Count, image.Methods.Select(m => exchanges.Aggregate(new TokenLabels(image).Of(m.Token), (t, e) => t == e.From ? e.To : t == e.To ? e.From : t)).Distinct().ToList());
    }

    [TestMethod]
    public void ZerosOfAStructFollowTheNumberOfItsType()
    {
        var portable = PortableProgram.Of(Extract("public static int M(int a) { Pair p = default; return p.X + a; }", Front))!;
        var zeros = portable.Image.Methods.Single(m => m.Token >> 24 == 0x7A);
        Assert.AreEqual(portable.Of(zeros.Owner) + 0x78000000, portable.Of(zeros.Token));
        Assert.AreNotEqual(zeros.Token, portable.Of(zeros.Token), "Neighbouring case: the type has moved.");
    }

    [TestMethod]
    public void TypeOfACatchInALongTableIsReplaced()
    {
        // A try of more than 255 bytes needs the long form of the table (ECMA-335 II.25.4.6).
        var sum = string.Concat(Enumerable.Repeat("a = checked(a * 31 + 1000000); ", 30));
        var image = Extract($"public static int M(int a) {{ try {{ {sum} return a; }} catch (OverflowException) {{ return 0; }} }}", Front);
        var method = PortableProgram.Of(image)!.Image.Methods.Single();
        Assert.HasCount(image.Methods.Single().Body.Length, method.Body);
        Assert.AreEqual(0x01000001, BinaryPrimitives.ReadInt32LittleEndian(method.Body.AsSpan(method.Body.Length - 4)));
    }

    [TestMethod]
    public void ProgramWhoseBytesNameNoTokenNeedsNoOtherForm()
    {
        Assert.IsNull(PortableProgram.Of(Extract("public static int M(int a) => a > 3 ? 1 : 2;")));
        Assert.IsNull(PortableProgram.Of(Extract("public static bool M(Cell a) => a == null;")));
        // A constant that looks like a token is none.
        Assert.IsNull(PortableProgram.Of(Extract("public static int M(int a) => a + 0x06000001;")));
        Assert.IsNotNull(PortableProgram.Of(Extract("public static int M(Cell a) => a.A;")));
    }

    private static ProofPlan Plan(string method, string front = "", string total = "a + b", string guard = "true")
    {
        var compilation = CallPreconditionTests.Compilation($$"""
            {{front}}
            public sealed class Cell { public int A; }
            public static class T
            {
                static int Sum(int a, int b) => {{total}};
                [Selvage.Verify] public static int Calls(int a, int b) { Selvage.Spec.Requires({{guard}}); Selvage.Spec.Ensures((int r) => r == a + b); return Sum(a, b); }
                [Selvage.Verify] public static bool Plain(Cell a) { Selvage.Spec.Ensures((bool r) => r == (a == null)); return a == null; }
            }
            """);
        using var buffer = new MemoryStream();
        var emitted = compilation.Emit(buffer);
        Assert.IsTrue(emitted.Success, string.Join("\n", emitted.Diagnostics));
        var image = buffer.ToArray();
        var bound = ContractProject.FromCompilation(compilation, CancellationToken.None);
        Assert.IsEmpty(bound.Errors, string.Join("\n", bound.Errors));
        var source = bound.CodeRules.Single(c => c.Signature.Contains($"::{method}(", StringComparison.Ordinal));
        var token = System.Reflection.Assembly.Load(image).GetType("T")!.GetMethod(method)!.MetadataToken;
        return ProofPlan.For(bound.Rules[source.Id], source, image, token, new Dictionary<string, EnumFact>(), null);
    }

    [TestMethod]
    public void FirstPartOfTheProofFileIsTheSameWhereverTheMembersStand()
    {
        const string front = "public static class Added { public static int One() => 1; public static int Two() => 2; }";
        var (here, moved) = (Plan("Calls"), Plan("Calls", front));
        Assert.AreNotEqual(here.Hull, moved.Hull);
        Assert.AreEqual(LeanEmitter.PortableDigest(here.Hull!), LeanEmitter.PortableDigest(moved.Hull!));
        foreach (var other in new[] { Plan("Calls", total: "b + a"), Plan("Calls", guard: "a > 0") })
        {
            Assert.AreNotEqual(LeanEmitter.PortableDigest(here.Hull!), LeanEmitter.PortableDigest(other.Hull!));
        }

        // The file that carries the proof over proves nothing about the first part and states what it takes from it.
        Assert.Contains("theorem carried : Portable.contract.Obligation Portable.Extracted.body → contract.Obligation Extracted.body", moved.Carried!);
        Assert.DoesNotContain("theorem required", moved.Carried!);
        Assert.Contains("theorem required : contract.Obligation Extracted.body", moved.Hull!);
        Assert.Contains("theorem required : contract.Obligation Extracted.body", moved.Direct!);
        Assert.DoesNotContain("Portable", moved.Direct!);
        Assert.AreEqual(moved.Direct, moved.Asked);
    }

    [TestMethod]
    public void ProofFileOfAProgramWithoutTokensHasOnePart()
    {
        var plan = Plan("Plain");
        Assert.IsNull(plan.Carried);
        Assert.IsNull(plan.Direct);
        Assert.AreEqual(plan.Hull, plan.Asked);
        Assert.DoesNotContain("Portable", plan.Hull!);
    }
}
