using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using Selvage.Backend.Lean;

namespace Selvage.Tests;

/// <summary>
/// The .NET runtime as the judge of the conformance cases: the bytes and operands that
/// <c>proofs/Selvage/Cil/Conformance.lean</c> runs in the CIL model are executed here for real. Both
/// have to give the recorded result, so a wrong table is noticed as well as a wrong model.
/// </summary>
[TestClass]
public sealed partial class ConformanceTests
{
    private sealed record Vectors(string Name, int Operands, int Result, byte[] Body, List<(ulong First, ulong Second, ulong? Expected)> Cases);

    [GeneratedRegex(@"def (\w+) : Vectors where\n  instruction := ""[^""]+""\n  operands := (\d+)\n  result := (\d+)\n  body := \[([^\]]+)\]\n  cases := \[([^\]]+)\]")]
    private static partial Regex Table();

    [GeneratedRegex(@"\((0x[0-9a-f]+), (0x[0-9a-f]+), (?:some (0x[0-9a-f]+)|none)\)")]
    private static partial Regex Case();

    private static ulong Number(string text) => ulong.Parse(text.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    private static List<Vectors> Read(string file)
        => Table().Matches(File.ReadAllText(Path.Combine(Repo.Root, "proofs", "Selvage", "Cil", file)).ReplaceLineEndings("\n")).Select(t => new Vectors(
            t.Groups[1].Value, int.Parse(t.Groups[2].Value, CultureInfo.InvariantCulture), int.Parse(t.Groups[3].Value, CultureInfo.InvariantCulture),
            t.Groups[4].Value.Split(", ").Select(b => (byte)Number(b)).ToArray(),
            Case().Matches(t.Groups[5].Value).Select(c => (Number(c.Groups[1].Value), Number(c.Groups[2].Value), c.Groups[3].Success ? Number(c.Groups[3].Value) : (ulong?)null)).ToList())).ToList();

    private static object Argument(int width, ulong bits) => width == 64 ? (object)unchecked((long)bits) : unchecked((int)(uint)bits);

    /// <summary>Runs exactly the IL of the body (after its tiny header) on the runtime; null is an overflow exception.</summary>
    private static ulong? Execute(MethodInfo method, Vectors table, ulong first, ulong second)
    {
        try
        {
            var result = method.Invoke(null, [Argument(table.Operands, first), Argument(table.Operands, second)]);
            return table.Result == 64 ? unchecked((ulong)(long)result!) : unchecked((uint)(int)result!);
        }
        catch (TargetInvocationException e) when (e.InnerException is OverflowException)
        {
            return null;
        }
    }

    private static MethodInfo Load(Vectors table, bool optimised)
    {
        Assert.AreEqual(2, table.Body[0] & 3, "tiny header");
        return RuntimeCode.Load(table.Result, [table.Operands, table.Operands], table.Body[1..], 8, optimised);
    }

    [TestMethod]
    [DataRow("ConformanceData.lean", 36, 1576, false, DisplayName = "tables of the runtime's own IL tests, unoptimised code")]
    [DataRow("ConformanceData.lean", 36, 1576, true, DisplayName = "tables of the runtime's own IL tests, optimised code")]
    [DataRow("Conformance.lean", 24, 156, false, DisplayName = "our own cases, unoptimised code")]
    [DataRow("Conformance.lean", 24, 156, true, DisplayName = "our own cases, optimised code")]
    public void RuntimeGivesTheRecordedResults(string file, int tables, int cases, bool optimised)
    {
        var all = Read(file);
        Assert.AreEqual(tables, all.Count);
        Assert.AreEqual(cases, all.Sum(t => t.Cases.Count), "Every case was read.");
        var wrong = new List<string>();
        foreach (var table in all)
        {
            var method = Load(table, optimised);
            foreach (var (first, second, expected) in table.Cases)
            {
                var actual = Execute(method, table, first, second);
                if (actual != expected)
                {
                    wrong.Add($"{table.Name} {first:x} {second:x}: recorded {expected?.ToString("x", CultureInfo.InvariantCulture) ?? "overflow"}, runtime {actual?.ToString("x", CultureInfo.InvariantCulture) ?? "overflow"}");
                }
            }
        }

        Assert.IsEmpty(wrong, string.Join("\n", wrong.Take(20)));
    }

    [TestMethod]
    public void EveryInstructionOfTheProfileHasACase()
    {
        var used = Read("ConformanceData.lean").Concat(Read("Conformance.lean"))
            .SelectMany(t => CilDecoder.Decode(t.Body).Method!.Code).Select(i => i.Op).ToHashSet();
        CollectionAssert.AreEquivalent(Enum.GetValues<CilOp>(), used.ToArray());
    }
}
