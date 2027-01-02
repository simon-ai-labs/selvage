using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Selvage.Backend.Lean;
using Selvage.Frontend.Ir;

namespace Selvage.Tests;

/// <summary>The builder with which C# puts an interpolated text of five and more parts together (ADR-40): what is described, and what stands next to it.</summary>
[TestClass]
public sealed class ProgramBuilderTests
{
    private static byte[] Emit(string name, string source, OptimizationLevel level = OptimizationLevel.Release, params MetadataReference[] references)
    {
        using var stream = new MemoryStream();
        var framework = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Where(p => Path.GetFileName(p) is "System.Runtime.dll" or "System.Private.CoreLib.dll" or "System.Memory.dll" or "System.Threading.dll" or "System.Runtime.Numerics.dll" or "System.Linq.dll" or "System.Collections.dll")
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p));
        var result = CSharpCompilation.Create(name, [CSharpSyntaxTree.ParseText("using System; using System.Runtime.CompilerServices; [assembly: System.Runtime.Versioning.TargetFramework(\".NETCoreApp,Version=v11.0\")]\n" + source)], references.Length > 0 ? references : framework,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: level)).Emit(stream);
        Assert.IsTrue(result.Success, string.Join("\n", result.Diagnostics));
        return stream.ToArray();
    }

    private static ProgramExtraction Extract(byte[] image, bool texts = true, string? beside = null)
    {
        using var pe = new PEReader(new MemoryStream(image));
        var md = pe.GetMetadataReader();
        var method = md.MethodDefinitions.Single(m => md.GetString(md.GetMethodDefinition(m).Name) == "M");
        return ProgramExtractor.Extract(image, MetadataTokens.GetToken(method), [], texts: texts ? IrText.Number : null, beside: beside);
    }

    private static ProgramExtraction Of(string members, OptimizationLevel level = OptimizationLevel.Release) => Extract(Emit("Built", "public static class T { " + members + " }", level));

    [TestMethod]
    [DataRow(OptimizationLevel.Release)]
    [DataRow(OptimizationLevel.Debug)]
    public void InterpolationWithFivePartsIsDescribed(OptimizationLevel level)
    {
        var extraction = Of("public static string M(string a, string b, string c) => $\"{a}-{b ?? \"x\"}-{c}\";", level);
        Expect.Covered(extraction);
        var image = extraction.Image!;
        Assert.IsTrue(image.HasTexts);
        CollectionAssert.AreEquivalent(new[] { ".start", ".literal", ".part", ".finish" }, image.Externals.Where(e => e.Kind == ExternalKind.Builder).Select(e => e.Operation).ToArray());
        Assert.IsTrue(image.Externals.All(e => !e.OnlyBeforeThrow));
        var method = image.Methods.Single(m => m.Token == image.Entry);
        Assert.AreEqual(ProgramBuilder.Kind, method.Locals[0]);
        Assert.Contains(i => i is { Op: ProgramOp.Place, Operand: 0 }, method.Code.Instructions);
        Assert.DoesNotContain(i => i.Op == ProgramOp.Ldloca, method.Code.Instructions);
        var text = ProgramText.Section(extraction, "M");
        foreach (var part in new[] { ".builder .start)", ".builder .literal)", ".builder .part)", ".builder .finish)", "[.builder" })
        {
            StringAssert.Contains(text, part);
        }
    }

    /// <summary>In a try C# creates the builder on the stack and stores it, because the variable must not be half written.</summary>
    [TestMethod]
    public void BuilderOfATryIsStored()
    {
        var extraction = Of("public static string M(string a, string b) { try { return $\"x{a}y{b}z\"; } catch (ArgumentException) { return b; } }");
        Expect.Accepted(extraction.Unsupported);
        var code = extraction.Image!.Methods[0].Code.Instructions;
        var start = extraction.Image.Externals.Single(e => e.Operation == ProgramBuilder.Start).Token;
        Assert.AreEqual(ProgramOp.Stloc, code.Zip(code.Skip(1)).Single(p => p.First.Op == ProgramOp.Newobj && p.First.Operand == start).Second.Op);
    }

    /// <summary>The message of an exception: a rule about exceptions sees the path, any other one has to exclude it, and both read the program with strings.</summary>
    [TestMethod]
    public void MessageWithFivePartsIsDescribed()
    {
        var extraction = Of("public static int M(int n, object a) { if (n < 0) throw new ArgumentException($\"{N()} or {N()} or {N()}\"); return n; } static string N() => null;");
        Expect.Accepted(extraction.Unsupported);
        Assert.IsTrue(extraction.Image!.HasTexts);
    }

    /// <summary>The address is a value of its own, so it may come from two variables.</summary>
    [TestMethod]
    public void AddressOfOneOfTwoBuildersIsDescribed()
        => Expect.Accepted(Of("public static string M(string a, bool c) { var h = new DefaultInterpolatedStringHandler(0, 1); var g = new DefaultInterpolatedStringHandler(0, 1); (c ? ref h : ref g).AppendFormatted(a); return h.ToStringAndClear(); }").Unsupported);

    /// <summary>What C# does with other holes, and what a user can write by hand.</summary>
    [TestMethod]
    [DataRow("public static string M(string a, int n) => $\"x{a}y{n}z\";", "with AppendFormatted ", DisplayName = "a number")]
    [DataRow("public static string M(int n) => $\"{n}\";", "with AppendFormatted ", DisplayName = "a number alone")]
    [DataRow("public static string M(string a, int n) => $\"x{a}y{n:X}z\";", "with AppendFormatted ", DisplayName = "a format")]
    [DataRow("public static string M(string a) => $\"{a,5}\";", "with AppendFormatted ", DisplayName = "an alignment")]
    [DataRow("public static string M(string a, object o) => $\"x{a}y{o}z\";", "with AppendFormatted ", DisplayName = "an object")]
    [DataRow("public static string M(string a, string b) => $\"x{a}y{b.AsSpan()}z\";", "with AppendFormatted ", DisplayName = "a span")]
    [DataRow("public static string M(string a) { var h = new DefaultInterpolatedStringHandler(0, 1, null); h.AppendFormatted(a); return h.ToStringAndClear(); }", "with .ctor ", DisplayName = "a format provider")]
    [DataRow("public static string M(string a) { var h = new DefaultInterpolatedStringHandler(0, 1); h.AppendFormatted(a); h.Clear(); return a; }", "with Clear ", DisplayName = "Clear")]
    [DataRow("public static string M(string a) { var h = new DefaultInterpolatedStringHandler(0, 1); var other = h; h.AppendFormatted(a); return other.ToStringAndClear(); }", "finds other values than it needs", DisplayName = "a copy")]
    [DataRow("public static string M(string a) { DefaultInterpolatedStringHandler h = default; h.AppendFormatted(a); return h.ToStringAndClear(); }", "without the constructor", DisplayName = "default")]
    [DataRow("static string N(DefaultInterpolatedStringHandler h) => h.ToStringAndClear(); public static string M(string a) => N($\"{a}\");", "T::N uses the address of a variable or a field for something else than reading a struct", DisplayName = "as a parameter")]
    [DataRow("static void N(ref DefaultInterpolatedStringHandler h) => h.AppendLiteral(\"x\"); public static string M(string a) { var h = new DefaultInterpolatedStringHandler(0, 1); N(ref h); return h.ToStringAndClear(); }", "finds other values than it needs", DisplayName = "by reference")]
    [DataRow("public ref struct Box { public DefaultInterpolatedStringHandler H; } public static string M(string a) { var b = new Box { H = new DefaultInterpolatedStringHandler(0, 1) }; b.H.AppendFormatted(a); return b.H.ToStringAndClear(); }", "T::M uses the address of a variable or a field for something else than reading a struct", DisplayName = "in a field")]
    public void OtherUsesOfTheBuilderStayOutside(string members, string reason)
    {
        var extraction = Of(members);
        Assert.IsNull(extraction.Image);
        Expect.Refused(reason, extraction.Unsupported);
    }

    /// <summary>A program that calls <c>SequenceEqual</c> is followed once more with the exact types (ADR-14). A builder is none of the types that are followed, and nothing goes through it.</summary>
    [TestMethod]
    public void BuilderStandsNextToSequenceEqual()
    {
        const string members = "public sealed class Row { public int N; } public sealed class Cell { public int N; } static bool Same(Row x, Row y) => x == y; "
            + "public static string M(Row[] a, Row[] b, string c) => System.Linq.Enumerable.SequenceEqual(a, b, System.Collections.Generic.EqualityComparer<Row>.Create(Same)) ? $\"{c}-{c}-{(c == null ? null : c)}\" : c;";
        var extraction = Of(members);
        Expect.Accepted(extraction.Unsupported);
        Assert.IsTrue(extraction.Image!.Externals.Any(e => e.Kind == ExternalKind.SequenceEqual) && extraction.Image.Externals.Any(e => e.Kind == ExternalKind.Builder));
    }

    [TestMethod]
    public void WithoutNumbersForTextsNothingIsKnownAboutABuilder()
        => Expect.Refused("The method T::M has an invalid path: the instruction finds other values than it needs, or one of a type outside the profile (IL offset 8)", Extract(Emit("Built", "public static class T { public static int M(int n) { if (n < 0) throw new System.Exception($\"{N()} or {N()} or {N()}\"); return n; } static string N() => null; }"), texts: false).Unsupported);

    /// <summary>A builder with the same name that another library or the assembly itself declares is not the one of .NET.</summary>
    [TestMethod]
    public void BuilderOfAnotherAssemblyIsNoneOfDotNet()
    {
        const string own = "namespace System.Runtime.CompilerServices { public ref struct DefaultInterpolatedStringHandler { public DefaultInterpolatedStringHandler(int a, int b) { } public void AppendLiteral(string s) { } public void AppendFormatted(string s) { } public string ToStringAndClear() => \"other\"; } }";
        var inside = Extract(Emit("Own", "public static class T { public static string M(string a, string b) => $\"x{a}y{b}z\"; } " + own));
        Assert.IsNull(inside.Image);
        Expect.Refused("DefaultInterpolatedStringHandler::AppendLiteral returns nothing", inside.Unsupported);
        Assert.DoesNotContain("builds a text with", inside.Unsupported!);
    }

    /// <summary>The model describes a new builder of .NET on the stack as a value. That of a library would be taken for an object, as any other struct (ADR-14, decision 10).</summary>
    [TestMethod]
    [DataRow("System.Runtime.CompilerServices.DefaultInterpolatedStringHandler", null, DisplayName = "that of .NET")]
    [DataRow("Lib::System.Runtime.CompilerServices.DefaultInterpolatedStringHandler", ".ctor, but its type is a struct in Lib.dll", DisplayName = "that of a library")]
    public void OnlyTheNewBuilderOfDotNetIsAValue(string type, string? reason)
    {
        var library = TestAssemblies.Compile("Lib", "namespace System.Runtime.CompilerServices { public struct DefaultInterpolatedStringHandler { public DefaultInterpolatedStringHandler(int a, int b) { } public void AppendFormatted(string s) { } public string ToStringAndClear() => \"other\"; } }");
        var image = TestAssemblies.Compile("User", "extern alias Lib; public static class T { public static string M(string a) => new "
            + type + "(0, 1).ToStringAndClear(); }", references: reason is null ? [TestAssemblies.Compile("Lib", "public class None { }")] : [library]);
        using var beside = TestAssemblies.Beside(library);

        var extraction = Extract(image, beside: beside.Path);

        Assert.AreEqual(reason is null, extraction.Image is not null, extraction.Unsupported);
        Expect.Answer(reason, extraction.Unsupported);
    }

    /// <summary>The members are looked up as every other one of another assembly.</summary>
    [TestMethod]
    public void MemberThatDotNetDoesNotHaveIsRefused()
        => Expect.Refused("DefaultInterpolatedStringHandler::AppendFormattex, which .NET does not have", Extract(TypeNames.WithBytes(Emit("Built", "public static class T { public static string M(string a, string b) => $\"x{a}y{b}z\"; }"), "AppendFormatted", "AppendFormattex"u8.ToArray())).Unsupported);

    /// <summary>In a changed DLL an object can stand where the builder takes a string. The runtime would read it as one.</summary>
    [TestMethod]
    [DataRow("0228", "0328", "uses an object, an array, a list, a comparer or a delegate as one of another type, or one whose type is not known (IL offset 24)", DisplayName = "an object")]
    [DataRow("0228", "0428", null, DisplayName = "another string")]
    public void PartOfAnotherTypeIsRefused(string from, string to, string? reason)
    {
        var image = Emit("Built", "public static class T { public static string M(string a, object b, string c) => $\"x{a}y{a}z\"; }");
        using var pe = new PEReader(new MemoryStream(image));
        var md = pe.GetMetadataReader();
        var token = MetadataTokens.GetToken(md.MethodDefinitions.Single(m => md.GetString(md.GetMethodDefinition(m).Name) == "M"));

        Expect.Answer(reason, Extract(TestAssemblies.WithCode(image, token, from, to)).Unsupported);
    }

    /// <summary>The builder is a struct. Only creating it is an exception from the rule for the structs of other assemblies, not a call through a table of methods it does not have.</summary>
    [TestMethod]
    [DataRow("28", null, DisplayName = "call")]
    [DataRow("6F", "DefaultInterpolatedStringHandler::AppendLiteral, but its type is a struct in .NET", DisplayName = "callvirt")]
    public void MemberOfTheBuilderIsNotCalledThroughATable(string opcode, string? reason)
    {
        var image = Emit("Built", "public static class T { public static string M(string a, string b) => $\"x{a}y{b}z\"; }");
        using var pe = new PEReader(new MemoryStream(image));
        var md = pe.GetMetadataReader();
        var method = MetadataTokens.GetToken(md.MethodDefinitions.Single(m => md.GetString(md.GetMethodDefinition(m).Name) == "M"));
        var literal = Convert.ToHexString(BitConverter.GetBytes(MetadataTokens.GetToken(md.MemberReferences.Single(m => md.GetString(md.GetMemberReference(m).Name) == "AppendLiteral"))));

        var unsupported = Extract(TestAssemblies.WithCode(image, method, "28" + literal, opcode + literal)).Unsupported;

        Expect.Answer(reason, unsupported);
    }

    /// <summary>The runtime looks up the namespace and the name of a type, not the two as one text. A reference that splits them elsewhere finds nothing and throws.</summary>
    [TestMethod]
    [DataRow("public static string M(string a, string b) => $\"x{a}y{b}z\";", "System.Runtime", "CompilerServices.DefaultInterpolatedStringHandler", "a type with the name 'CompilerServices.DefaultInterpolatedStringHandler' and the namespace 'System.Runtime'", DisplayName = "the builder")]
    [DataRow("public static bool M(System.Numerics.BigInteger a) => a > 5L;", "System", "Numerics.BigInteger", "a type with the name 'Numerics.BigInteger' and the namespace 'System'", DisplayName = "BigInteger")]
    [DataRow("public static int M(object a, int b) { lock (a) { return b; } }", "System", "Threading.Monitor", "a type with the name 'Threading.Monitor' and the namespace 'System'", DisplayName = "Monitor")]
    public void NamespaceAndNameOfATypeAreNotOneText(string members, string space, string name, string reason)
    {
        // Both texts have to be in the metadata: as a name with a dot, which only a namespace of the source can have.
        var fillers = string.Join(" ", new[] { space, name }.Select((n, i) => $"namespace {n} {{ public class Filler{i} {{ }} }}"));
        var image = Emit("Split", "public static class T { " + members + " } " + fillers);
        Expect.Accepted(Extract(image).Unsupported, "Neighbouring case: the reference of the compiler.");
        using (var pe = new PEReader(new MemoryStream(image, writable: false)))
        {
            var md = pe.GetMetadataReader();
            string Whole(TypeReference type) => md.GetString(type.Namespace) + "." + md.GetString(type.Name);
            var handle = md.TypeReferences.Single(t => Whole(md.GetTypeReference(t)) == space + "." + name);
            var at = pe.PEHeaders.MetadataStartOffset + md.GetTableMetadataOffset(TableIndex.TypeRef) + (MetadataTokens.GetRowNumber(handle) - 1) * md.GetTableRowSize(TableIndex.TypeRef);
            var heap = pe.PEHeaders.MetadataStartOffset + md.GetHeapMetadataOffset(HeapIndex.String);
            int Offset(string text)
            {
                var found = image.AsSpan(heap, md.GetHeapSize(HeapIndex.String)).IndexOf(System.Text.Encoding.UTF8.GetBytes("\0" + text + "\0"));
                Assert.IsGreaterThanOrEqualTo(0, found, text);
                return found + 1;
            }

            // The row: the scope, the name, the namespace, each in two bytes.
            BitConverter.GetBytes(checked((ushort)Offset(name))).CopyTo(image, at + 2);
            BitConverter.GetBytes(checked((ushort)Offset(space))).CopyTo(image, at + 4);
        }

        var extraction = Extract(image);
        Assert.IsNull(extraction.Image, "It is not taken for the type of .NET.");
        Expect.Refused(reason, extraction.Unsupported);
        Assert.Throws<Exception>(Run, "Neither does the runtime.");

        void Run()
        {
            var method = System.Reflection.Assembly.Load(image).GetType("T")!.GetMethod("M")!;
            method.Invoke(null, [.. method.GetParameters().Select(p => p.ParameterType == typeof(string) ? "a" : p.ParameterType == typeof(int) ? 1 : new object())]);
        }
    }

    [TestMethod]
    public void MemberNeedsItsWholeSignature()
    {
        var handler = typeof(DefaultInterpolatedStringHandler);
        Assert.AreEqual(ProgramBuilder.Name, handler.FullName);
        // The signatures of the table are those of the members .NET has.
        foreach (var (name, signature, member) in new (string, byte[], MethodBase?)[]
        {
            (".ctor", [0x20, 2, 1, 8, 8], handler.GetConstructor([typeof(int), typeof(int)])),
            ("AppendLiteral", [0x20, 1, 1, 0x0E], handler.GetMethod("AppendLiteral", [typeof(string)])),
            ("AppendFormatted", [0x20, 1, 1, 0x0E], handler.GetMethod("AppendFormatted", [typeof(string)])),
            ("ToStringAndClear", [0x20, 0, 0x0E], handler.GetMethod("ToStringAndClear", [])),
        })
        {
            Assert.IsNotNull(member, name);
            var described = ProgramBuilder.Member(1, name, signature)!;
            Assert.HasCount(member.GetParameters().Length + 1, described.Parameters, name);
            Assert.AreEqual(ProgramBuilder.Kind, described.Parameters[0]);
            Assert.AreEqual(member is MethodInfo { ReturnType: var type } && type == typeof(string), described.Returns is not null, name);
            Assert.IsNull(ProgramBuilder.Member(1, name, [.. signature, 0x0E]), name);
            Assert.IsNull(ProgramBuilder.Member(1, name, [0x00, .. signature[1..]]), "A static one: " + name);
        }

        Assert.IsNull(ProgramBuilder.Member(1, "AppendFormatted", [0x20, 1, 1, 0x1C]), "An object.");
        Assert.IsNull(ProgramBuilder.Member(1, "Append", [0x20, 1, 1, 0x0E]));
    }

    /// <summary>The check of the paths, for code that no compiler writes. Lean refuses the same (<c>ConformanceExamples.lean</c>).</summary>
    [TestMethod]
    [DataRow(new byte[] { }, null, DisplayName = "as C# does it")]
    [DataRow(new byte[] { 0x16, 0x16, 0x73, 1, 0, 0, 0x0A, 0x0A }, null, DisplayName = "stored again")]
    [DataRow(new byte[] { 0x16, 0x16, 0x73, 1, 0, 0, 0x0A, 0x26 }, null, DisplayName = "dropped")]
    [DataRow(new byte[] { 0x16, 0x16, 0x73, 1, 0, 0, 0x0A, 0x25, 0x0A, 0x26 }, "finds other values than it needs, or one of a type outside the profile (IL offset 16)", DisplayName = "copied on the stack")]
    [DataRow(new byte[] { 0x06, 0x0A }, "finds other values than it needs, or one of a type outside the profile (IL offset 9)", DisplayName = "read from the variable")]
    [DataRow(new byte[] { 0x02, 0x0A }, "finds other values than it needs, or one of a type outside the profile (IL offset 10)", DisplayName = "a string in its place")]
    [DataRow(new byte[] { 0x12, 0, 0x25, 0x26, 0x26 }, null, DisplayName = "its address twice")]
    [DataRow(new byte[] { 0x12, 0, 0x10, 0 }, "finds other values than it needs, or one of a type outside the profile (IL offset 11)", DisplayName = "its address in a parameter")]
    [DataRow(new byte[] { 0x02, 0x03, 0x28, 3, 0, 0, 0x0A }, "finds other values than it needs, or one of a type outside the profile (IL offset 11)", DisplayName = "a string as its address")]
    [DataRow(new byte[] { 0x12, 0, 0x16, 0x28, 3, 0, 0, 0x0A }, "finds other values than it needs, or one of a type outside the profile (IL offset 12)", DisplayName = "a number as a part")]
    public void PathsKnowTheBuilderAndItsAddress(byte[] more, string? reason)
    {
        var image = Of("public static string M(string a, string b) => $\"x{a}y{b}z\";").Image!;
        var entry = image.Methods[0];
        var at = entry.Code.Instructions.First(i => i.Operand == image.Externals.Single(e => e.Operation == ".start").Token).Next;
        int Token(string operation) => image.Externals.Single(e => e.Operation == operation).Token;
        // The tokens of the row stand for the members, in the order of the table.
        var il = more.ToArray();
        for (var i = 0; i + 4 < il.Length; i++)
        {
            if (il[i] is 0x28 or 0x73 && il[i + 4] == 0x0A)
            {
                BitConverter.GetBytes(Token(il[i + 1] == 1 ? ".start" : ".part")).CopyTo(il, i + 1);
                i += 4;
            }
        }

        byte[] body = [.. entry.Body[..(12 + at)], .. il, .. entry.Body[(12 + at)..]];
        BitConverter.GetBytes(BitConverter.ToInt32(body, 4) + il.Length).CopyTo(body, 4);
        var code = ProgramStrings.Resolve(ProgramBuilder.Resolve(ProgramDecoder.Decode(body, true).Code!, entry.Locals));
        var changed = image with { Methods = [entry with { Body = body, Code = code }, .. image.Methods.Skip(1)] };
        Expect.Answer(reason, ProgramPaths.Analyze(changed).Invalid);
    }
}
