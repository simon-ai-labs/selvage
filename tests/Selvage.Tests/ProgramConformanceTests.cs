using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;

namespace Selvage.Tests;

/// <summary>
/// The .NET runtime as the judge of the cases <c>proofs/Selvage/Program/Conformance.lean</c> runs in the model of programs: unsigned
/// numbers, division, shifts and conversions. Which exception ends a case is compared as well.
/// </summary>
[TestClass]
public sealed partial class ProgramConformanceTests
{
    [GeneratedRegex(@"def (\w+) : Numbers where\n  instruction := ""[^""]+""\n  first := (\d+)\n  second := (\d+)\n  result := (\d+)\n  body := \[([^\]]+)\]\n  cases := \[([^\]]+)\]")]
    private static partial Regex Table();

    [GeneratedRegex(@"\((0x[0-9a-f]+), (0x[0-9a-f]+), \.(\w+)(?: (0x[0-9a-f]+))?\)")]
    private static partial Regex Case();

    private static ulong Number(string text) => ulong.Parse(text.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    private static object Argument(int width, ulong bits) => width == 64 ? (object)unchecked((long)bits) : unchecked((int)(uint)bits);

    private static string Run(MethodInfo method, object[] arguments)
    {
        try
        {
            return method.Invoke(null, arguments) switch
            {
                long wide => $"value {unchecked((ulong)wide):x}",
                var narrow => $"value {unchecked((uint)(int)narrow!):x}",
            };
        }
        catch (TargetInvocationException e) when (e.InnerException is OverflowException)
        {
            return "overflow ";
        }
        catch (TargetInvocationException e) when (e.InnerException is DivideByZeroException)
        {
            return "divideByZero ";
        }
    }

    [TestMethod]
    [DataRow("ConformanceData.lean", 56, 975, false, DisplayName = "tables of the runtime's own IL tests, unoptimised code")]
    [DataRow("ConformanceData.lean", 56, 975, true, DisplayName = "tables of the runtime's own IL tests, optimised code")]
    [DataRow("Conformance.lean", 14, 203, false, DisplayName = "our own cases, unoptimised code")]
    [DataRow("Conformance.lean", 14, 203, true, DisplayName = "our own cases, optimised code")]
    public void RuntimeGivesTheRecordedResults(string file, int tables, int cases, bool optimised)
    {
        var all = Table().Matches(File.ReadAllText(Path.Combine(Repo.Root, "proofs", "Selvage", "Program", file)).ReplaceLineEndings("\n"));
        Assert.HasCount(tables, all);
        var wrong = new List<string>();
        var read = 0;
        foreach (var table in all.Select(t => t.Groups))
        {
            int[] widths = [.. new[] { table[2].Value, table[3].Value }.Select(w => int.Parse(w, CultureInfo.InvariantCulture)).Where(w => w > 0)];
            var body = table[5].Value.Split(", ").Select(b => (byte)Number(b)).ToArray();
            var method = RuntimeCode.Load(int.Parse(table[4].Value, CultureInfo.InvariantCulture), widths, body[1..], 8, optimised);
            foreach (var row in Case().Matches(table[6].Value).Select(c => c.Groups))
            {
                read++;
                var recorded = $"{row[3].Value} {(row[4].Success ? Number(row[4].Value).ToString("x", CultureInfo.InvariantCulture) : "")}";
                var actual = Run(method, [.. widths.Select((w, i) => Argument(w, Number(row[i + 1].Value)))]);
                if (actual != recorded)
                {
                    wrong.Add($"{table[1].Value} {row[1].Value} {row[2].Value}: recorded {recorded}, runtime {actual}");
                }
            }
        }

        Assert.AreEqual(cases, read, "Every case was read.");
        Assert.IsEmpty(wrong, string.Join("\n", wrong.Take(20)));
    }
}
