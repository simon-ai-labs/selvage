using System.Globalization;

namespace Selvage.Tests;

/// <summary>The bodies that stand for members of .NET (assumptions A20 to A38). They are trusted, so each of them is written down here byte by byte, and a change of the code that makes them cannot change one unseen.</summary>
[TestClass]
public sealed class DescribedCodeTests
{
    private const string Types = """
        using System; using System.Collections.Generic; using System.Linq;
        public class Broken : Exception { public Broken(string why) : base(why) { } }
        public class Denied : ArgumentException { public Denied() { } }
        """;

    private static ProgramImage Program(string members)
    {
        var image = TestAssemblies.Compile("Described", $"{Types}\npublic static class T {{ {members} }}\n");
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        var token = MetadataTokens.GetToken(md.TypeDefinitions.Select(md.GetTypeDefinition).Single(t => md.GetString(t.Name) == "T").GetMethods().Single(m => md.GetString(md.GetMethodDefinition(m).Name) == "M"));
        var extraction = ProgramExtractor.Extract(image, token, [], texts: IrText.Number);
        Assert.IsNull(extraction.Unsupported, members);
        return extraction.Image!;
    }

    private static string Line(string title, ProgramMethod? method)
    {
        Assert.IsNotNull(method, title);
        var direct = ProgramDecoder.Decode(method.Body, false);
        Assert.IsNotNull(direct.Code, title);
        Assert.HasCount(direct.Code.Instructions.Count, method.Code.Instructions, title);
        Assert.AreEqual(8, method.Code.MaxStack, title);
        return $"{title}: {Convert.ToHexString(method.Body)}";
    }

    private static void AreEqual(string expected, IEnumerable<string> actual)
        => Assert.AreEqual(expected.ReplaceLineEndings("\n"), string.Join('\n', actual));

    // issue 496
    [TestMethod]
    public void BodiesOfNullableAndOfAStructOfZeros()
    {
        ProgramShape[] shapes = [ProgramShape.Bool, ProgramShape.Int32, ProgramShape.Int64];
        (string Name, int Parameters)[] members = [("get_HasValue", 0), ("GetValueOrDefault", 0), ("GetValueOrDefault", 1), ("get_Value", 0), (".ctor", 1)];
        AreEqual("""
            Bool get_HasValue 0: 160214FE032A
            Bool GetValueOrDefault 0: 32022D02162A027B0000007D2A
            Bool GetValueOrDefault 1: 32022D02032A027B0000007D2A
            Bool get_Value 0: 42022D06730100007C7A027B0000007D2A
            Bool .ctor 1: 2202037D0000007D2A
            Int32 get_HasValue 0: 160214FE032A
            Int32 GetValueOrDefault 0: 32022D02162A027B0100007D2A
            Int32 GetValueOrDefault 1: 32022D02032A027B0100007D2A
            Int32 get_Value 0: 42022D06730100007C7A027B0100007D2A
            Int32 .ctor 1: 2202037D0100007D2A
            Int64 get_HasValue 0: 160214FE032A
            Int64 GetValueOrDefault 0: 36022D03166A2A027B0200007D2A
            Int64 GetValueOrDefault 1: 32022D02032A027B0200007D2A
            Int64 get_Value 0: 42022D06730100007C7A027B0200007D2A
            Int64 .ctor 1: 2202037D0200007D2A
            initobj: 062A
            """,
            [.. shapes.SelectMany(s => members.Select(m => Line($"{s} {m.Name} {m.Parameters}", ProgramOptional.Method(0x0A000001, ProgramOptional.Class(s), m.Name, m.Parameters)))),
                Line("initobj", ProgramStruct.ZeroMethod(0x02000003, "Point"))]);
    }

    // issue 496
    [TestMethod]
    public void BodiesOfString()
    {
        var text = ProgramKind.Of(ProgramStrings.Class);
        var literals = new Dictionary<int, string> { [0x76000007] = "ab", [0x76000003] = "b", [0x76000009] = "" };
        ProgramMethod? Method(string name, bool isStatic, params ProgramKind[] parameters) => ProgramStrings.Method(0x0A000001, name, isStatic, parameters);
        ProgramMethod Sought(bool atEnd, bool ofText, params string[] sought) => ProgramStrings.Sought(0x0A000001, new ProgramSearch(atEnd, ofText), sought, literals);
        AreEqual("""
            op_Equality: 133008004B00000000000000022D050314FE012A032D02162A027B0400007B20FFFFFF7F5F037B0400007B20FFFFFF7F5F2E02162A027B0400007B20FFFFFF7F5F2D02172A027B0200007B037B0200007B280600007B2A
            op_Inequality: 133008004E00000000000000022D050314FE032A032D02172A027B0400007B20FFFFFF7F5F037B0400007B20FFFFFF7F5F2E02172A027B0400007B20FFFFFF7F5F2D02162A027B0200007B037B0200007B280600007B16FE012A
            Equals, static: 133008004B00000000000000022D050314FE012A032D02162A027B0400007B20FFFFFF7F5F037B0400007B20FFFFFF7F5F2E02162A027B0400007B20FFFFFF7F5F2D02172A027B0200007B037B0200007B280600007B2A
            Equals, static, comparison: 133008005500000000000000041A2E0672000000707A022D050314FE012A032D02162A027B0400007B20FFFFFF7F5F037B0400007B20FFFFFF7F5F2E02162A027B0400007B20FFFFFF7F5F2D02172A027B0200007B037B0200007B280600007B2A
            Equals: 133008004B00000000000000022D050314FE012A032D02162A027B0400007B20FFFFFF7F5F037B0400007B20FFFFFF7F5F2E02162A027B0400007B20FFFFFF7F5F2D02172A027B0200007B037B0200007B280600007B2A
            Equals, comparison: 133008005500000000000000041A2E0672000000707A022D050314FE012A032D02162A027B0400007B20FFFFFF7F5F037B0400007B20FFFFFF7F5F2E02162A027B0400007B20FFFFFF7F5F2D02172A027B0200007B037B0200007B280600007B2A
            IsNullOrEmpty: 56022D02172A027B0400007B20FFFFFF7F5F16FE012A
            get_Length: 36027B0400007B20FFFFFF7F5F2A
            .ctor: 3E02037D0200007B02047D0400007B2A
            a literal: 4228050000762003000000730300007B2A
            get_Chars nowhere: 1A72000000707A
            get_Chars 0: DA0320000000004025000000027B0400007B20FFFFFF7F5F20000000003006730200007C7A027B0200007B280000017B2A72000000707A
            get_Chars 0 1: 133008007E000000000000000320000000004025000000027B0400007B20FFFFFF7F5F20000000003006730200007C7A027B0200007B280000017B2A032001000000403D000000027B0400007B20FFFFFF7F5F20010000003006730200007C7A027B0200007B2807000076280600007B2C0620620000002A027B0200007B280100017B2A72000000707A
            StartsWith, character: 92027B0400007B20FFFFFF7F5F20010000002F02162A027B0200007B280000017B03FE012A
            EndsWith, character: 133008006100000000000000027B0400007B20FFFFFF7F5F20010000002F02162A027B0400007B20FFFFFF7F5F2001000000330F027B0200007B280000017B03FE012A027B0200007B2807000076280600007B2C09206200000003FE012A027B0200007B280010017B03FE012A
            StartsWith: 13300800A800000000000000041A2E0672000000707A032D0672000000707A037B0200007B2803000076280600007B3963000000027B0400007B20FFFFFF7F5F20010000002F02162A027B0400007B20FFFFFF7F5F20010000003311027B0200007B2803000076280600007B2A027B0200007B2807000076280600007B2C02162A027B0200007B280000017B20620000002E02162A172A037B0200007B2809000076280600007B3902000000172A72000000707A
            EndsWith: 133008000901000000000000041A2E0672000000707A032D0672000000707A037B0200007B2807000076280600007B3963000000027B0400007B20FFFFFF7F5F20020000002F02162A027B0400007B20FFFFFF7F5F20020000003311027B0200007B2807000076280600007B2A027B0200007B280010017B20620000002E02162A027B0200007B280110017B20610000002E02162A172A037B0200007B2803000076280600007B3963000000027B0400007B20FFFFFF7F5F20010000002F02162A027B0400007B20FFFFFF7F5F20010000003311027B0200007B2803000076280600007B2A027B0200007B2807000076280600007B2C02172A027B0200007B280010017B20620000002E02162A172A72000000707A
            """,
            [
                Line("op_Equality", Method("op_Equality", true, text, text)),
                Line("op_Inequality", Method("op_Inequality", true, text, text)),
                Line("Equals, static", Method("Equals", true, text, text)),
                Line("Equals, static, comparison", Method("Equals", true, text, text, ProgramKind.Other)),
                Line("Equals", Method("Equals", false, text)),
                Line("Equals, comparison", Method("Equals", false, text, ProgramKind.Other)),
                Line("IsNullOrEmpty", Method("IsNullOrEmpty", true, text)),
                Line("get_Length", Method("get_Length", false)),
                Line(".ctor", ProgramStrings.Made),
                Line("a literal", ProgramStrings.Literal(0x70000001, 0x76000005, "abc")),
                Line("get_Chars nowhere", ProgramStrings.Read(0x0A000001, [], literals)),
                Line("get_Chars 0", ProgramStrings.Read(0x0A000001, [0], literals)),
                Line("get_Chars 0 1", ProgramStrings.Read(0x0A000001, [0, 1], literals)),
                Line("StartsWith, character", Sought(false, false)),
                Line("EndsWith, character", Sought(true, false)),
                Line("StartsWith", Sought(false, true, "b", "")),
                Line("EndsWith", Sought(true, true, "ab", "b")),
            ]);
    }

    // issue 496
    [TestMethod]
    public void BodiesOfQuestionsForAKeyAndOfTheNamesOfAnEnum()
    {
        var (self, text) = (ProgramKind.Object, ProgramKind.Of(ProgramStrings.Class));
        ProgramMethod OrDefault(ProgramKind key, ProgramKind value, bool given) => ProgramQuestions.OrDefault(0x2B000001, self, key, value, given, "GetValueOrDefault");
        AreEqual("""
            Contains int: 3602036A2800000078166AFE032A
            Contains string: 6A032D0672000000707A02037B0200007B2800000078166AFE032A
            ContainsKey string: 6A032D06730600007C7A02037B0200007B2800000078166AFE032A
            get_Item int int: 7202036A2800000078166A3306730700007C7A02036A2801000078692A
            get_Item string long: B2032D06730600007C7A02037B0200007B2800000078166A3306730700007C7A02037B0200007B28010000782A
            GetValueOrDefault int int: 86022D06730600007C7A02036A2800000078166A3302162A02036A2801000078692A
            GetValueOrDefault string long: CA022D06730600007C7A032D06730600007C7A02037B0200007B2800000078166A3303166A2A02037B0200007B28010000782A
            GetValueOrDefault string int, given: CA022D06730600007C7A032D06730600007C7A02037B0200007B2800000078166A3302042A02037B0200007B2801000078692A
            ToString of one name: 560220FFFFFFFF330672000080702A02280500007B2A
            ToString of four names: FE022000000000330672000080702A022001000000330672010080702A022002000000330672020080702A022004030201330672030080702A02280500007B2A
            ToString of five names: 133008004D00000000000000022000000000330672000080702A022001000000330672010080702A022002000000330672020080702A022003000000330672030080702A0220FF000000330672040080702A02280500007B2A
            """,
            [
                Line("Contains int", ProgramQuestions.Contains(0x0A000001, self, ProgramKind.Int32, false, "Contains")),
                Line("Contains string", ProgramQuestions.Contains(0x0A000001, self, text, false, "Contains")),
                Line("ContainsKey string", ProgramQuestions.Contains(0x0A000001, self, text, true, "ContainsKey")),
                Line("get_Item int int", ProgramQuestions.Item(0x0A000001, self, ProgramKind.Int32, ProgramKind.Int32, "get_Item")),
                Line("get_Item string long", ProgramQuestions.Item(0x0A000001, self, text, ProgramKind.Int64, "get_Item")),
                Line("GetValueOrDefault int int", OrDefault(ProgramKind.Int32, ProgramKind.Int32, false)),
                Line("GetValueOrDefault string long", OrDefault(text, ProgramKind.Int64, false)),
                Line("GetValueOrDefault string int, given", OrDefault(text, ProgramKind.Int32, true)),
                Line("ToString of one name", ProgramWritten.Method(0x02000002, ProgramKind.Int32, [(-1, 0x70800000)], "Tone")),
                Line("ToString of four names", ProgramWritten.Method(0x02000002, ProgramKind.Int32, [(0, 0x70800000), (1, 0x70800001), (2, 0x70800002), (0x01020304, 0x70800003)], "Tone")),
                Line("ToString of five names", ProgramWritten.Method(0x02000002, new ProgramKind(ProgramShape.Byte), [(0, 0x70800000), (1, 0x70800001), (2, 0x70800002), (3, 0x70800003), (255, 0x70800004)], "Tone")),
            ]);
    }

    // issue 496
    [TestMethod]
    public void BodiesThatTheExtractorWrites()
    {
        // All that is no method of the assembly.
        IEnumerable<string> Of(string members)
            => Program(members).Methods.Where(m => m.Token >> 24 != 0x06).Select(m => Line($"{m.Token:X8} {m.Name}", m));

        AreEqual("""
            0A000009 System.ArgumentNullException::ThrowIfNull: 2A022D06730300007C7A2A
            70000001 System.String::a literal: 4228010000762001000000730300007B2A
            7B000003 System.String::.ctor: 3E02037D0200007B02047D0400007B2A
            0A000009 System.Math::Max: 2202032F02032A022A
            0A00000A System.Math::Min: 2202033102032A022A
            0A00000B System.Math::Clamp: 6203043106730400007C7A02032F02032A02043102042A022A
            0A000009 System.Math::Max: 2202033402032A022A
            0A00000A System.Math::Min: 2202033602032A022A
            0A00000B System.Math::Clamp: 6203043606730400007C7A02033402032A02043602042A022A
            0A000007 System.Exception::.ctor: 46022D06730500007C7A027409000001262A
            70000001 System.String::a literal: 4228010000762001000000730300007B2A
            7B000003 System.String::.ctor: 3E02037D0200007B02047D0400007B2A
            0A000008 System.ArgumentException::.ctor: 46022D06730500007C7A02740A000001262A
            2B000001 System.Linq.Enumerable::Any: BE022D06730300007C7A032D06730300007C7A020203FE06350000777331000077142832000077283300007716FE012A
            77000035 the condition of System.Linq.Enumerable::Any: 2E02036F3000007716FE012A
            2B000001 System.Linq.Enumerable::All: B2022D06730300007C7A032D06730300007C7A020203FE0634000077733100007714283200007728330000772A
            77000034 the condition of System.Linq.Enumerable::All: 2202036F300000772A
            04000001 T::Most: 1A202C0100002A
            04000001 T::Name: 1A72010000702A
            0A000009 System.String::op_Equality: 133008004B00000000000000022D050314FE012A032D02162A027B0400007B20FFFFFF7F5F037B0400007B20FFFFFF7F5F2E02162A027B0400007B20FFFFFF7F5F2D02172A027B0200007B037B0200007B280600007B2A
            70000001 System.String::a literal: 4228010000762002000000730300007B2A
            7B000003 System.String::.ctor: 3E02037D0200007B02047D0400007B2A
            """,
            [
                .. Of("public static int M(object a) { ArgumentNullException.ThrowIfNull(a); return 1; }"),
                .. Of("public static int M(int a) => Math.Clamp(Math.Max(a, 1), 0, Math.Min(a, 10));"),
                .. Of("public static ulong M(ulong a) => Math.Clamp(Math.Max(a, 1), 0, Math.Min(a, 10));"),
                .. Of("public static int M(int a) => a > 0 ? 1 : throw new Broken(\"a\");"),
                .. Of("public static int M(int a) => a > 0 ? 1 : throw new Denied();"),
                .. Of("public static bool M(IEnumerable<int> a) => a.Any(x => x > 1);"),
                .. Of("public static bool M(IEnumerable<int> a) => a.All(x => x > 1);"),
                .. Of("private static readonly int Most = 300; public static int M(int a) => a + Most;"),
                .. Of("private static readonly string Name = \"ab\"; public static bool M(string a) => a == Name;"),
            ]);
    }

    /// <summary>The searches through an array or a list (ADR-74). <c>scanOf</c> in <c>proofs/Selvage/Program/Scans.lean</c> recognises exactly these instructions; another order costs the proof and never makes one.</summary>
    // issue 568
    [TestMethod]
    public void BodiesOfSearches()
    {
        string[] members =
        [
            "public static bool M(IEnumerable<int> a) => a.Any();",
            "public static int M(IEnumerable<int> a) => a.Count();",
            "public static int M(IEnumerable<int> a) => a.Count(x => x > 1);",
            "public static int M(IEnumerable<int> a) => a.First(x => x > 1);",
            "public static int M(IEnumerable<int> a) => a.FirstOrDefault(x => x > 1);",
        ];
        const string start = "022D0673030000" + "7C7A";
        const string begin = start + "032D0673030000" + "7C7A026F200000750A160B";
        const string pass = "07062F1902076F210000750C03086F220000752C02082A0717580B2BE3";
        AreEqual($"""
            System.Linq.Enumerable::Any 0 []: 4E{start}026F3000007516FE032A
            System.Linq.Enumerable::Count 0 []: 42{start}026F200000752A
            System.Linq.Enumerable::Count 75000023 [Int32, Int32, Int32]: 133008003C00000023000075{begin}160C07062F190302076F210000756F220000752C040817580C0717580B2BE3082A
            System.Linq.Enumerable::First 75000024 [Int32, Int32, Int32]: 133008003E00000024000075{begin}{pass}730100007C7A
            System.Linq.Enumerable::FirstOrDefault 75000025 [Int32, Int32, Int32, Int32]: 133008003A00000025000075{begin}{pass}092A
            """,
            members.Select(m => Program(m).Methods.Single(m => m.Name.StartsWith("System.Linq", StringComparison.Ordinal)))
                .Select(m => $"{m.Name} {m.LocalsToken.ToString("X", CultureInfo.InvariantCulture)} [{string.Join(", ", m.Locals.Select(l => l.Shape))}]: {Convert.ToHexString(m.Body)}"));
        AreEqual("""
            75000020 SequenceLength System.Linq.Enumerable::the length of the sequence
            75000021 SequenceItem System.Linq.Enumerable::an entry of the sequence
            75000022 DelegateInvoke delegate Invoke
            """,
            Program(members[2]).Externals.Where(e => e.Token >> 24 == 0x75).Select(e => $"{e.Token.ToString("X8", CultureInfo.InvariantCulture)} {e.Kind} {e.Name}"));
    }

    /// <summary>The methods of a query and the loop of its end (ADR-75). <c>gatherOf</c> in <c>proofs/Selvage/Program/Gathers.lean</c> recognises exactly this loop.</summary>
    // issue 569
    [TestMethod]
    public void BodiesOfQueries()
    {
        var program = Program("public static long[] M(int[] a) => a.Where(x => x > 1).Select(x => (long)x).ToArray();");
        AreEqual("""
            System.Linq.Enumerable::Where 2B000001: A6022D06730300007C7A032D06730300007C7A027500000074252D072602730D00007403730E0000742A
            System.Linq.Enumerable::Select 2B000002: A6022D06730300007C7A032D06730300007C7A027500000074252D072602730D0000740373450000742A
            System.Linq.Enumerable::ToArray 2B000003: AA022D06730300007C7A027520000074252D072602732D0000742835000074258E692D06267E320000742A
            a query of System.Linq.Enumerable::the positions 74000007:
            a query of System.Linq.Enumerable::the entry at a position 74000008:
            a query of System.Linq.Enumerable over an array or a list::the positions 74000009: 32027B040000746F0F0000742A
            a query of System.Linq.Enumerable over an array or a list::the entry at a position 7400000A: 5202027B04000074036F100000747D03000074172A
            a query of System.Linq.Enumerable::Where::the positions 7400000B: 32027B050000746F070000742A
            a query of System.Linq.Enumerable::Where::the entry at a position 7400000C: F6027B05000074036F080000742D02162A027B06000074027B050000747B030000746F110000742D02162A02027B050000747B030000747D03000074172A
            a query of System.Linq.Enumerable over an array or a list::.ctor 7400000D: 2202037D040000742A
            a query of System.Linq.Enumerable::Where::.ctor 7400000E: 3E02037D0500007402047D060000742A
            a query of System.Linq.Enumerable::the positions 74000027:
            a query of System.Linq.Enumerable::the entry at a position 74000028:
            a query of System.Linq.Enumerable over an array or a list::the positions 74000029: 32027B240000746F2F0000742A
            a query of System.Linq.Enumerable over an array or a list::the entry at a position 7400002A: 5202027B24000074036F300000747D23000074172A
            a query of System.Linq.Enumerable::Where::the positions 7400002B: 32027B250000746F270000742A
            a query of System.Linq.Enumerable::Where::the entry at a position 7400002C: F6027B25000074036F280000742D02162A027B26000074027B250000747B230000746F310000742D02162A02027B250000747B230000747D23000074172A
            a query of System.Linq.Enumerable over an array or a list::.ctor 7400002D: 2202037D240000742A
            a query of System.Linq.Enumerable::Where::.ctor 7400002E: 3E02037D2500007402047D260000742A
            System.Linq.Enumerable::the entries of a query 74000035: 133008003000000036000074026F270000740A28330000740C160B07062F1B02076F280000742C0C08027B2300007428340000740717580B2BE1082A
            a query of System.Linq.Enumerable::Select::the positions 74000043: 32027B410000746F070000742A
            a query of System.Linq.Enumerable::Select::the entry at a position 74000044: BA027B41000074036F080000742D02162A02027B42000074027B410000747B030000746F460000747D23000074172A
            a query of System.Linq.Enumerable::Select::.ctor 74000045: 3E02037D4100007402047D420000742A
            """,
            program.Methods.Where(m => m.Token >> 24 != 6)
            .Select(m => $"{m.Name} {m.Token.ToString("X", CultureInfo.InvariantCulture)}: {Convert.ToHexString(m.Body)}".TrimEnd()));
    }

    // issue 496
    [TestMethod]
    public void ExceptionsThatDescribedMethodsThrow()
    {
        string[] members =
        [
            "public static int M(int? a) => a.Value;",
            "public static char M(string a) => a[1];",
            "public static int M(object a) { ArgumentNullException.ThrowIfNull(a); return 1; }",
            "public static bool M(IEnumerable<int> a) => a.Any(x => x > 1);",
            "public static int M(int a) => Math.Clamp(a, 0, 10);",
            "public static int M(int a) => a > 0 ? 1 : throw new Denied();",
            "public static int M(Dictionary<string, int> a) => a[\"b\"];",
            "public static int M(IReadOnlyDictionary<string, int> a) => a.GetValueOrDefault(\"b\");",
        ];
        AreEqual("""
            7C000001 Exception System.InvalidOperationException::.ctor invalidOperation 0 nothing
            7C000002 Exception System.IndexOutOfRangeException::.ctor indexOutOfRange 0 nothing
            7C000003 Exception System.ArgumentNullException::.ctor argumentNull 0 nothing
            7C000003 Exception System.ArgumentNullException::.ctor argumentNull 0 nothing
            7C000004 Exception System.ArgumentException::.ctor argument 0 nothing
            7C000005 Exception System.NullReferenceException::.ctor nullReference 0 nothing
            7C000006 Exception System.ArgumentNullException::.ctor argumentNull 0 nothing, 7C000007 Exception System.Collections.Generic.KeyNotFoundException::.ctor other 0 nothing
            7C000006 Exception System.ArgumentNullException::.ctor argumentNull 0 nothing
            """,
            members.Select(m => string.Join(", ", Program(m).Externals.Where(e => e.Token >> 24 == 0x7C)
                .Select(e => $"{e.Token.ToString("X8", CultureInfo.InvariantCulture)} {e.Kind} {e.Name} {e.Exception} {e.Parameters.Count} {e.Returns?.Shape.ToString() ?? "nothing"}"))));
    }
}
