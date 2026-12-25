namespace Selvage.Tests;

/// <summary>
/// The metadata keeps the namespace, the name and the type around a nested one apart. Joined to one text, two types can read alike (issue 292); no compiler writes such names, so the tests change the DLL.
/// </summary>
[TestClass]
public sealed class TypeNameTests
{
    private static int Token(byte[] image, string method)
    {
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        return MetadataTokens.GetToken(md.MethodDefinitions.Single(m => md.StringComparer.Equals(md.GetMethodDefinition(m).Name, method)));
    }

    private static string? Program(byte[] image) => ProgramExtractor.Extract(image, Token(image, "M"), [], texts: IrText.Number).Unsupported;

    private static string? Single(byte[] image) => CilExtractor.Extract(image, Token(image, "M")).Extraction!.Decoding.Reason;

    /// <summary>The method needs none of the renamed references: which type a name in the tables means is a question for the whole assembly.</summary>
    [TestMethod]
    [DataRow("TimeZoneInfo", "", "System.TimeZoneInfo")]
    [DataRow("BigInteger", "System", "Numerics.BigInteger")]
    [DataRow("AdjustmentRule", "System", "TimeZoneInfo/AdjustmentRule")]
    [DataRow("TimeZoneInfo", "System", "[Zone")]
    [DataRow("TimeZoneInfo", "System", "Zone]")]
    [DataRow("TimeZoneInfo", "System", "|")]
    [DataRow("TimeZoneInfo", "Zones", "Zone", false, DisplayName = "another type of that assembly")]
    public void ReferenceThatReadsLikeAnotherOneIsRefused(string old, string space, string name, bool refused = true)
    {
        var image = TestAssemblies.Compile("Names", "using System; public static class T { public static int M(int a) => a; static object Z; static bool X() => Z is TimeZoneInfo || Z is TimeZoneInfo.AdjustmentRule || Z is System.Numerics.BigInteger; }"
            + TypeNames.Spare(space, name));
        Assert.IsNull(Program(image), "Neighbouring case: the DLL of the compiler.");
        Assert.IsNull(Single(image));

        var changed = TypeNames.RenameReference(image, old, space, name);

        var reason = refused ? $"The assembly refers to a type with the name '{name}' and the namespace '{space}'. No compiler writes the two like that, and the type could be taken for another one; that is outside the profile." : null;
        Assert.AreEqual(reason, Program(changed));
        Assert.AreEqual(reason, Single(changed));
    }

    /// <summary>The runtime looks for a nested type with its namespace as well, and the text does not show that one.</summary>
    [TestMethod]
    public void NestedReferenceWithANamespaceIsRefused()
    {
        var image = TestAssemblies.Compile("Names", "using System; public static class T { public static int M(int a) => a; static bool X(object z) => z is TimeZoneInfo.AdjustmentRule; } " + TypeNames.Spare("System", "AdjustmentRule"));
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        var nested = md.TypeReferences.Single(t => md.StringComparer.Equals(md.GetTypeReference(t).Name, "AdjustmentRule"));

        Assert.AreEqual("The assembly refers to a type with the name 'AdjustmentRule' and the namespace 'System'. No compiler writes the two like that, and the type could be taken for another one; that is outside the profile.",
            Program(TypeNames.Rename(image, nested, "System", "AdjustmentRule")));
    }

    /// <summary>The text has U+FFFD for each byte that is no UTF-8, so two names read alike that the runtime tells apart. The method needs none of these names.</summary>
    [TestMethod]
    [DataRow("Tag1", DisplayName = "a type of the assembly")]
    [DataRow("Tag2", DisplayName = "its namespace")]
    [DataRow("Tag3", DisplayName = "a method")]
    [DataRow("Tag4", DisplayName = "a field")]
    [DataRow("Tag5", DisplayName = "a type of another assembly")]
    [DataRow("Tag6", DisplayName = "the namespace of that one")]
    [DataRow("Tag7", DisplayName = "a method of another assembly")]
    [DataRow("Tag8", DisplayName = "another assembly")]
    [DataRow("Tag9", null, DisplayName = "a parameter, whose name nothing compares")]
    public void NameWithBytesThatAreNoUtf8IsRefused(string old, string? text = "Ta\uFFFDg")
    {
        var library = TestAssemblies.Compile("Tag8", "namespace Tag6 { public class Tag5 { public static void Tag7() { } } }");
        var image = TestAssemblies.Compile("Names", "namespace Tag2 { public class Tag1 { int Tag4; } } public static class T { public static int M(int a) => a; static void Tag3(int Tag9) => Tag6.Tag5.Tag7(); }", references: [library]);
        Assert.IsNull(Program(TypeNames.WithBytes(image, old, "Ta\u00E9"u8.ToArray())), "Neighbouring case: a letter of two bytes.");

        foreach (var bytes in new byte[][] { [(byte)'T', (byte)'a', 0xFE, (byte)'g'], [(byte)'T', (byte)'a', 0xC3, (byte)'g'] })
        {
            var changed = TypeNames.WithBytes(image, old, bytes);

            var reason = text is null ? null : Lost(text);
            Assert.AreEqual(reason, Program(changed));
            Assert.AreEqual(reason, Single(changed));
        }
    }

    /// <summary>Written out it is a character like any other one, but a library next to the DLL can have a name that reads the same.</summary>
    [TestMethod]
    public void NameWithTheReplacementCharacterItselfIsRefused()
        => Assert.AreEqual(Lost("\uFFFDX"), Program(TypeNames.WithBytes(TestAssemblies.Compile("Names", "public class Tag1 { } public static class T { public static int M(int a) => a; }"), "Tag1", "\uFFFDX"u8.ToArray())));

    private static string Lost(string text) => $"The assembly has the name '{text}' in its metadata. Its character U+FFFD can stand for bytes that are no UTF-8, so the name could be taken for another one; that is outside the profile.";

    /// <summary><c>newarr</c> names the type of its entries, also where it is a primitive one. The number, a blank, a sign or a list would do for <c>Enum.TryParse</c>, but the runtime finds no such type.</summary>
    [TestMethod]
    [DataRow("Int32", null)]
    [DataRow("    8", "System.    8")]
    [DataRow("8", "System.8")]
    [DataRow("+8", "System.+8")]
    [DataRow(" Int32", "System. Int32")]
    [DataRow("Int32,Int32", "System.Int32,Int32")]
    [DataRow("int32", "System.int32")]
    [DataRow("Int33", "System.Int33")]
    public void PrimitiveTypeCountsOnlyWithItsName(string name, string? shown)
    {
        var image = TestAssemblies.Compile("Names", "public static class T { public static int M(int a) { var x = new int[2]; x[1] = a; return x[1]; } }" + TypeNames.Spare("System", name));

        Assert.AreEqual(shown is null ? null : $"T::M creates an array of {shown} (IL offset 1); a new array holds integers, bool, enums, strings or objects of a class of the assembly.",
            Program(TypeNames.RenameReference(image, "Int32", "System", name)));
    }

    [TestMethod]
    [DataRow("One", "A", "B.C", "Two", "A.B", "C", "A.B.C", DisplayName = "the namespace ends elsewhere")]
    [DataRow("One", "", "Outer/In", "Outer", "", "Outer", "Outer/In", DisplayName = "a slash like a nested type")]
    [DataRow("One", "A", "C", "Two", "A", "C", "A.C", DisplayName = "the same names")]
    [DataRow("In", "A", "In", "Side", "", "In", "Outer/In", DisplayName = "nested, with another namespace")]
    [DataRow("One", "A", "B.C", "Two", "A.B", "D", null, DisplayName = "a dot in a name that no other type has")]
    public void TwoTypesThatReadAlikeAreRefused(string first, string firstSpace, string firstName, string second, string secondSpace, string secondName, string? alike)
    {
        var image = TestAssemblies.Compile("Names", "public class One { } public class Two { } public class Outer { public class In { } public class Side { } } public static class T { public static int M(int a) => a; } "
            + TypeNames.Spare("A", "C", "D", "A.B", "B.C", "Outer/In", "In", "Outer"));
        Assert.IsNull(Program(image), "Neighbouring case: the DLL of the compiler.");

        var changed = TypeNames.RenameDefinition(TypeNames.RenameDefinition(image, first, firstSpace, firstName), second, secondSpace, secondName);

        var reason = alike is null ? null : $"The assembly has two types whose namespace and name read {alike}. No compiler writes that, and one could be taken for the other; that is outside the profile.";
        Assert.AreEqual(reason, Program(changed));
        Assert.AreEqual(reason, Single(changed));
    }

    /// <summary>For an attribute the runtime joins the two before it compares, so any split of the name counts; not so one more character.</summary>
    [TestMethod]
    [DataRow("", "System.Runtime.InteropServices.UnmanagedCallersOnlyAttribute", true)]
    [DataRow("System", "Runtime.InteropServices.UnmanagedCallersOnlyAttribute", true)]
    [DataRow("System.Runtime.InteropServices", "UnmanagedCallersOnlyAttribute", true)]
    [DataRow("", "UnmanagedCallersOnlyAttribute", false)]
    [DataRow("System", "InteropServices.UnmanagedCallersOnlyAttribute", false)]
    public void AttributeCountsWhereverItsNameIsSplit(string space, string name, bool refused)
    {
        var image = TestAssemblies.Compile("Names", "public class Mark : System.Attribute { } public static class T { [Mark] public static int M(int a) => a; } "
            + TypeNames.Spare(space, name));
        Assert.IsNull(Single(image));

        Assert.AreEqual(refused ? "The method is synchronized or has another special form; the runtime does more than its IL says." : null, Single(TypeNames.RenameDefinition(image, "Mark", space, name)));
    }

    /// <summary>A contract names the method by its text. A type a contract cannot name reads like none it can.</summary>
    [TestMethod]
    [DataRow("One", "N", "One", "N.One")]
    [DataRow("One", "", "N.One", "N\\.One")]
    [DataRow("One", "", "Outer/In", "Outer\\/In")]
    [DataRow("One", "Outer/In", "One", "Outer\\/In.One")]
    [DataRow("One", "", "A\\B", "A\\\\B")]
    [DataRow("One", "", "One,Two", "One\\,Two")]
    [DataRow("One", "System", "Int32", "\\System.Int32", DisplayName = "the name of a primitive type")]
    [DataRow("One", "System", "Int33", "System.Int33")]
    [DataRow("In", "", "In", "Outer/In")]
    [DataRow("In", "N", "In", "Outer/N.In")]
    public void SignatureTellsEveryTypeApart(string old, string space, string name, string text)
    {
        var image = TestAssemblies.Compile("Names", $"public class One {{ }} public class Outer {{ public class In {{ }} }} public static class T {{ public static void M({(old == "In" ? "Outer.In" : old)} a) {{ }} }} "
            + TypeNames.Spare(space, name));
        var changed = TypeNames.RenameDefinition(image, old, space, name);

        using var stream = new MemoryStream(changed);
        Assert.AreEqual($"System.Void T::M({text})", AssemblyInspector.Methods(stream).Single(m => m.Signature.Contains("::M(", StringComparison.Ordinal)).Signature);
    }

    private const string Domain = "namespace D { public enum Kind { Low, High } } public enum Other : long { X }";

    private static Dictionary<string, string> Enums(byte[] user, byte[] domain)
    {
        using var directory = new TempDirectory();
        var dll = Path.Combine(directory.Path, "User.dll");
        File.WriteAllBytes(dll, user);
        File.WriteAllBytes(Path.Combine(directory.Path, "Domain.dll"), domain);
        return AssemblyInspector.Inspect(dll).Enums.ToDictionary(e => e.Key, e => e.Value.Underlying);
    }

    /// <summary>A reference to <c>Kind</c> in <c>D</c> finds nothing in a DLL that has <c>D.Kind</c> without a namespace. If two types have the name, nobody knows here which one it finds.</summary>
    [TestMethod]
    public void EnumOfAnotherDllIsFoundOnlyByTheSameNames()
    {
        var domain = TestAssemblies.Compile("Domain", Domain + TypeNames.Spare("D.Kind", "D", "Kind"));
        var user = TestAssemblies.Compile("User", "public static class T { public static D.Kind M(D.Kind a) => a; }", references: [domain]);

        Assert.AreEqual("System.Int32", Enums(user, domain)["D.Kind"]);
        Assert.IsEmpty(Enums(user, TypeNames.RenameDefinition(domain, "Kind", "", "D.Kind")));
        Assert.IsEmpty(Enums(user, TypeNames.RenameDefinition(domain, "Other", "D", "Kind")));
    }

    /// <summary>What derives from the <c>System.Enum</c> of another library is no enum for the runtime.</summary>
    [TestMethod]
    [DataRow("B03F5F7F11D50A3A", 1)]
    [DataRow("0011223344556677", 0)]
    public void EnumDerivesFromTheOneOfDotNet(string key, int expected)
    {
        var image = TestAssemblies.Compile("User", "public enum Kind { Low } public static class T { public static Kind M(Kind a) => a; }");

        Assert.HasCount(expected, Enums(TestAssemblies.WithReference(image, "System.Private.CoreLib", key: key), []));
    }

    /// <summary>
    /// Compilers do write odd names, but no dot, no slash and nothing that is no UTF-8 into one and no namespace for a nested type: the classes C# makes for lambdas, iterators, collection expressions and types of one file, here from a file
    /// with dots and spaces in its path, and everything in the shared framework.
    /// </summary>
    [TestMethod]
    public void NamesOfCompilersAreAccepted()
    {
        const string source = """
            using System; using System.Collections.Generic;
            file class Hidden { public int V; }
            public class C : IReadOnlyDictionary<string, int>
            {
                int IReadOnlyDictionary<string, int>.this[string k] => 0; IEnumerable<string> IReadOnlyDictionary<string, int>.Keys { get { yield return "a"; } } IEnumerable<int> IReadOnlyDictionary<string, int>.Values { get { yield return 1; } }
                int IReadOnlyCollection<KeyValuePair<string, int>>.Count => 0; bool IReadOnlyDictionary<string, int>.ContainsKey(string k) => false; bool IReadOnlyDictionary<string, int>.TryGetValue(string k, out int v) { v = 0; return false; }
                IEnumerator<KeyValuePair<string, int>> IEnumerable<KeyValuePair<string, int>>.GetEnumerator() { yield break; } System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() { yield break; }
            }
            public static class T
            {
                public static int M(int a) => new Hidden { V = a }.V;
                static Func<int> X(int b) => () => b; static object Y() => new { A = 1, B = new[] { 1, 2, 3, 4, 5 } }; static IReadOnlyList<int> Z(int a) => [a, a]; static ReadOnlySpan<int> W() => [1, 2, 3, 4];
            }
            """;
        var compilation = CSharpCompilation.Create("Odd", [CSharpSyntaxTree.ParseText(source, path: "/a.b/My File.g.v1,2.cs", encoding: Encoding.UTF8)], TestAssemblies.Runtime, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release));
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        Assert.IsTrue(result.Success, string.Join('\n', result.Diagnostics));
        Assert.IsNull(Program(stream.ToArray()));

        foreach (var file in Directory.EnumerateFiles(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "*.dll").Concat(Directory.EnumerateFiles(AppContext.BaseDirectory, "*.dll")))
        {
            using var pe = new PEReader(File.OpenRead(file));
            if (!pe.HasMetadata)
            {
                continue;
            }

            var md = pe.GetMetadataReader();
            var odd = md.TypeDefinitions.Select(md.GetTypeDefinition).Select(t => (t.Name, t.Namespace, IsNested: !t.GetDeclaringType().IsNil))
                .Concat(md.TypeReferences.Select(md.GetTypeReference).Select(t => (t.Name, t.Namespace, IsNested: t.ResolutionScope.Kind == HandleKind.TypeReference)))
                .Where(t => md.GetString(t.Name).AsSpan().IndexOfAny("./\uFFFD") >= 0 || (t.IsNested && md.GetString(t.Namespace).Length > 0)).Select(t => $"{md.GetString(t.Namespace)} {md.GetString(t.Name)}");
            Assert.IsEmpty(odd, file);
        }
    }

    /// <summary>C# allows it. A contract writes the name like that of .NET, so the method is there, and the answer must not be that it is missing.</summary>
    [TestMethod]
    [DataRow("System.Int32 T::M(System.String,System.String)", "System.String")]
    [DataRow("System.Object T::N(System.Int32)", "System.Object")]
    [DataRow("System.Int32 T::K(System.Text)", null, DisplayName = "a name in System that no primitive type has")]
    [DataRow("System.Int32 T::L(System.String)", null, DisplayName = "the string of .NET")]
    public void OwnTypeWithTheNameOfAPrimitiveOneIsNamedAsTheReason(string signature, string? own)
    {
        using var directory = new TempDirectory();
        var dll = Path.Combine(directory.Path, "Own.dll");
        File.WriteAllBytes(dll, TestAssemblies.Compile("Own", "namespace System { public class String { } public class Object { } public class Text { } } "
            + "public static class T { public static int M(System.String o, string a) => 0; public static System.Object N(int a) => null; public static int K(System.Text o) => 0; public static int L(string a) => 0; }"));

        var resolution = AssemblyInspector.Resolve(AssemblyInspector.Inspect(dll), signature);

        Assert.AreEqual(own is null ? null : Codes.UnsupportedExtraction, resolution.Code);
        Assert.AreEqual(own is null ? null : $"The signature of the method has a type {own} of its own, which could not be told from the one of .NET; that is outside the profile.", resolution.Message);
        Assert.AreEqual(Codes.TargetNotFound, AssemblyInspector.Resolve(AssemblyInspector.Inspect(dll), signature.Replace("T::", "T::Not", StringComparison.Ordinal)).Code, "Neighbouring case: no such method.");
    }
}
