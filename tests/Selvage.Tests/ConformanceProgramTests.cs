namespace Selvage.Tests;

/// <summary>
/// The whole programs of <c>proofs/Selvage/Cil/ConformancePrograms.lean</c> on the .NET runtime and in the
/// C# decoder. Lean runs the same bytes in the CIL model (<c>ConformanceRuns.lean</c>).
/// </summary>
[TestClass]
public sealed partial class ConformanceProgramTests
{
    private const string Refused = "refused as an invalid program";

    private sealed record Run(ulong[] Arguments, string Outcome);

    private sealed record Program(int[] Parameters, int Returns, byte[] Body, bool Valid, List<Run> Runs);

    [GeneratedRegex(@"def (valid|damaged|rejected)\d+ : List [^\n]+ := \[\n(.*?)\]\n\n", RegexOptions.Singleline)]
    private static partial Regex Part();

    [GeneratedRegex(@"⟨\[([^\]]*)\], (32|64), \[([^\]]*)\], (true|false),\n    \[(.*?)\]⟩")]
    private static partial Regex Entry();

    [GeneratedRegex(@"\(\[([^\]]*)\], \.([^)]+)\)")]
    private static partial Regex Case();

    [GeneratedRegex(@"^  \[([^\]]*)\]", RegexOptions.Multiline)]
    private static partial Regex Bytes();

    private static readonly string Text = File.ReadAllText(Path.Combine(Repo.Root, "proofs", "Selvage", "Cil", "ConformancePrograms.lean")).ReplaceLineEndings("\n");

    private static string Parts(string list) => string.Join("\n", Part().Matches(Text).Where(m => m.Groups[1].Value == list).Select(m => m.Groups[2].Value));

    private static IEnumerable<string> Split(string list) => list.Split(", ", StringSplitOptions.RemoveEmptyEntries);

    private static ulong Number(string text) => ulong.Parse(text.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    private static byte[] Body(string list) => Split(list).Select(b => (byte)Number(b)).ToArray();

    private static List<Program> Read(string list)
        => Entry().Matches(Parts(list)).Select(e => new Program(
            Split(e.Groups[1].Value).Select(w => int.Parse(w, CultureInfo.InvariantCulture)).ToArray(),
            int.Parse(e.Groups[2].Value, CultureInfo.InvariantCulture),
            Body(e.Groups[3].Value),
            e.Groups[4].Value == "true",
            Case().Matches(e.Groups[5].Value).Select(c => new Run(Split(c.Groups[1].Value).Select(Number).ToArray(), c.Groups[2].Value)).ToList())).ToList();

    private static List<byte[]> Rejected() => Bytes().Matches(Parts("rejected")).Select(m => Body(m.Groups[1].Value)).ToList();

    private static MethodInfo Load(Program program, bool optimised)
    {
        var tiny = (program.Body[0] & 3) == 2;
        return RuntimeCode.Load(program.Returns, program.Parameters, program.Body[(tiny ? 1 : 12)..],
            tiny ? 8 : program.Body[2] | (program.Body[3] << 8), optimised);
    }

    /// <summary>The end of a run on the runtime, written as in the Lean file.</summary>
    private static string Execute(MethodInfo method, Program program, Run run)
    {
        try
        {
            var arguments = run.Arguments.Select((bits, i) => program.Parameters[i] == 64 ? (object)unchecked((long)bits) : unchecked((int)(uint)bits)).ToArray();
            return method.Invoke(null, arguments) switch
            {
                long value => $"i64 0x{value:x}",
                int value => $"i32 0x{value:x}",
                var other => $"unexpected {other}",
            };
        }
        catch (TargetInvocationException e) when (e.InnerException is OverflowException)
        {
            return "threw";
        }
        catch (TargetInvocationException e) when (e.InnerException is InvalidProgramException)
        {
            return Refused;
        }
    }

    [TestMethod]
    [DataRow(false, DisplayName = "unoptimised code")]
    [DataRow(true, DisplayName = "optimised code")]
    public void ValidProgramsEndOnTheRuntimeAsRecorded(bool optimised)
    {
        var programs = Read("valid");
        Assert.HasCount(160, programs);
        Assert.AreEqual(1280, programs.Sum(p => p.Runs.Count), "Every run was read.");
        var wrong = new List<string>();
        foreach (var program in programs)
        {
            var method = Load(program, optimised);
            wrong.AddRange(program.Runs.Select(r => (Run: r, Actual: Execute(method, program, r))).Where(x => x.Actual != x.Run.Outcome)
                .Select(x => $"{Convert.ToHexString(program.Body)} ({string.Join(", ", x.Run.Arguments.Select(a => a.ToString("x", CultureInfo.InvariantCulture)))}): recorded {x.Run.Outcome}, runtime {x.Actual}"));
        }

        Assert.IsEmpty(wrong, string.Join("\n", wrong.Take(20)));
    }

    [TestMethod]
    public void DamagedProgramsDecodeAndRejectedOnesDoNot()
    {
        var damaged = Read("damaged");
        var rejected = Rejected();
        Assert.HasCount(240, damaged);
        Assert.HasCount(80, rejected);

        foreach (var body in damaged.Concat(Read("valid")).Select(p => p.Body))
        {
            Expect.Accepted(CilDecoder.Decode(body).Reason, Convert.ToHexString(body));
        }

        foreach (var body in rejected)
        {
            var decoding = CilDecoder.Decode(body);
            Assert.IsNull(decoding.Method, Convert.ToHexString(body));
            Assert.IsFalse(string.IsNullOrEmpty(decoding.Reason), "A refusal names its reason.");
        }
    }

    /// <summary>The check of the paths here, the one in Lean and the one of the generator say the same.</summary>
    [TestMethod]
    public void ValidPathsAreRecognizedAsRecorded()
    {
        var programs = Read("valid").Concat(Read("damaged")).ToList();
        Assert.IsGreaterThan(20, programs.Count(p => !p.Valid));
        foreach (var program in programs)
        {
            var reason = Reason(program);
            Assert.AreEqual(program.Valid, reason is null, $"{Convert.ToHexString(program.Body)}: {reason}");
        }
    }

    /// <summary>
    /// What the model accepts as valid code the runtime does not refuse, and it ends as recorded. Where only the
    /// run ends in the model and another path is invalid, the runtime does the same or refuses the method. Left out
    /// are runs that are stuck or do not end in the model, and runs that return a value of another width than the
    /// method declares: the runtime cuts such a value off instead of refusing the method.
    /// </summary>
    [TestMethod]
    [DataRow(false, DisplayName = "unoptimised code")]
    [DataRow(true, DisplayName = "optimised code")]
    public void DamagedProgramsEndOnTheRuntimeAsRecordedOrAreRefusedAsInvalid(bool optimised)
    {
        var ending = Read("damaged").SelectMany(p => p.Runs.Where(r => r.Outcome == "threw" || r.Outcome.StartsWith($"i{p.Returns} ", StringComparison.Ordinal)).Select(r => (Program: p, Run: r))).ToList();
        Assert.IsGreaterThan(100, ending.Count(e => e.Program.Valid));
        Assert.IsGreaterThan(10, ending.Count(e => !e.Program.Valid));
        var wrong = ending.Select(e => (e.Run.Outcome, e.Program.Valid, Actual: Execute(Load(e.Program, optimised), e.Program, e.Run), Body: Convert.ToHexString(e.Program.Body)))
            .Where(e => e.Actual != e.Outcome && (e.Valid || e.Actual != Refused)).ToList();

        Assert.IsEmpty(wrong, string.Join("\n", wrong));
    }

    private static string? Reason(Program program)
    {
        static CilWidth Width(int bits) => bits == 64 ? CilWidth.W64 : CilWidth.W32;
        return CilPaths.Invalid(CilDecoder.Decode(program.Body).Method!, program.Parameters.Select(Width).ToList(), Width(program.Returns));
    }

    private static Program Of(string parameters, int returns, string body)
        => new(Split(parameters).Select(w => int.Parse(w, CultureInfo.InvariantCulture)).ToArray(), returns, Convert.FromHexString(body.Replace(" ", "", StringComparison.Ordinal)), true, []);

    private static string EndForZero(Program program, bool optimised) => Execute(Load(program, optimised), program, new Run(program.Parameters.Select(_ => 0UL).ToArray(), ""));

    /// <summary>Each reason once. The run for zero arguments takes a valid path where there is one; the runtime refuses it all the same.</summary>
    [TestMethod]
    [DataRow("32", 32, "1A 02 2D 02 1B 2A 2A", "the instruction finds too few values on the stack (IL offset 5)")]
    [DataRow("32", 32, "22 02 2D 02 1B 2A 17 58 2A", "the instruction finds too few values on the stack (IL offset 6)")]
    [DataRow("32, 32", 32, "2A 02 2D 02 1B 2A 02 03 0E 07 2A", "the method has no such parameter (IL offset 7)")]
    [DataRow("32", 32, "1E 02 2D 02 1B 2A 17 17", "no instruction starts here (IL offset 7)")]
    [DataRow("32", 32, "1A 02 2D FF 1B 2A 00", "no instruction starts here (IL offset 2)")]
    [DataRow("32", 32, "22 02 2D 02 1B 2A 17 17 2A", "the method does not return exactly one value of its result type (IL offset 7)")]
    [DataRow("32", 32, "26 02 2D 03 00 17 2A 17 2B FB", "paths meet here with different values on the stack (IL offset 4)")]
    [DataRow("32", 32, "13 30 01 00 08 00 00 00 00 00 00 00 02 2D 02 1B 2A 17 17 2A", "the stack is deeper than the method header allows (IL offset 7)")]
    public void InvalidPathNamesItsReasonAndIsRefusedByTheRuntime(string parameters, int returns, string body, string reason)
    {
        var program = Of(parameters, returns, body);

        Assert.AreEqual("The method has an invalid path: " + reason + ".", Reason(program));
        Assert.AreEqual(Refused, EndForZero(program, optimised: false));
        Assert.AreEqual(Refused, EndForZero(program, optimised: true));
    }

    /// <summary>Different widths are refused by the model; the runtime accepts some of them and cuts a value off, so it is not asked for a refusal.</summary>
    [TestMethod]
    [DataRow("32, 64", 32, "12 02 03 58 2A", "the operands have different widths (IL offset 2)")]
    [DataRow("32, 64", 32, "22 02 03 2E 02 16 2A 17 2A", "the operands have different widths (IL offset 2)")]
    [DataRow("64", 32, "0A 02 2A", "the method does not return exactly one value of its result type (IL offset 1)")]
    public void DifferentWidthsAreInvalid(string parameters, int returns, string body, string reason)
        => StringAssert.EndsWith(Reason(Of(parameters, returns, body)), reason + ".");

    [TestMethod]
    [DataRow("32", 32, "1E 02 2D 02 1B 2A 16 2A", "i32 0x5", DisplayName = "both paths return")]
    [DataRow("32", 32, "12 16 2A 26 2A", "i32 0x0", DisplayName = "invalid code that no path reaches")]
    [DataRow("32", 64, "2A 02 2D 03 17 2B 02 00 18 6A 2A", "i64 0x1", DisplayName = "paths meet with the same stack")]
    public void ValidPathsRunOnTheRuntime(string parameters, int returns, string body, string outcome)
    {
        var program = Of(parameters, returns, body);

        Expect.Accepted(Reason(program));
        Assert.AreEqual(outcome, EndForZero(program, optimised: false));
        Assert.AreEqual(outcome, EndForZero(program, optimised: true));
    }

    /// <summary>The cases of the self-tests are no part of the library: a user project would build them with every proof.</summary>
    [TestMethod]
    [DataRow("pack/Contents.targets", DisplayName = "the SDK package")]
    [DataRow("src/Selvage.Cli/Selvage.Cli.csproj", DisplayName = "the tool")]
    public void NoPackageShipsTheSelfTestsOfAnyModel(string project)
    {
        var library = System.Xml.Linq.XDocument.Load(Repo.Root + "/" + project).Descendants("None")
            .Single(e => e.Attribute("Include")!.Value.EndsWith(@"proofs\Selvage\**\*.lean", StringComparison.Ordinal));

        Assert.AreEqual(@"$(RepoRoot)proofs\Selvage\**\Conformance*.lean", library.Attribute("Exclude")?.Value);
    }

    /// <summary>A build compiles what <c>Selvage.lean</c> imports. The proof of a rule on numbers with a point imports a module that nothing else in the library needs.</summary>
    // issue 176
    [TestMethod]
    public void EveryShippedModuleIsCompiledWithTheLibrary()
    {
        var root = Path.Combine(Repo.Root, "proofs");
        var reached = new HashSet<string>(StringComparer.Ordinal);
        var open = new Stack<string>(["Selvage"]);
        while (open.TryPop(out var module))
        {
            var file = Path.Combine([root, .. module.Split('.')]) + ".lean";
            if (reached.Add(module))
            {
                foreach (var line in File.ReadLines(file).Where(l => l.StartsWith("import Selvage", StringComparison.Ordinal)))
                {
                    open.Push(line["import ".Length..].Trim());
                }
            }
        }

        var shipped = Directory.EnumerateFiles(Path.Combine(root, "Selvage"), "*.lean", SearchOption.AllDirectories)
            .Where(f => !Path.GetFileName(f).StartsWith("Conformance", StringComparison.Ordinal))
            .Select(f => Path.ChangeExtension(Path.GetRelativePath(root, f), null).Replace(Path.DirectorySeparatorChar, '.')).Prepend("Selvage");
        CollectionAssert.AreEquivalent(shipped.ToList(), reached.ToList());
    }

    /// <summary>The samples prove against the copy that 'selvage init' wrote; an old copy would leave every rule open.</summary>
    [TestMethod]
    public void SamplesHoldTheLibraryThatIsShipped()
    {
        static Dictionary<string, string> Library(params string[] root)
        {
            var directory = Path.Combine([Repo.Root, .. root, "Selvage"]);
            return Directory.EnumerateFiles(directory, "*.lean", SearchOption.AllDirectories)
                .Where(f => !Path.GetFileName(f).StartsWith("Conformance", StringComparison.Ordinal))
                .ToDictionary(f => Path.GetRelativePath(directory, f), f => File.ReadAllText(f).ReplaceLineEndings("\n"));
        }

        var shipped = Library("proofs");
        var copy = Library("samples", "Starter", "proofs");
        CollectionAssert.AreEquivalent(shipped.Keys, copy.Keys);
        foreach (var (file, text) in shipped)
        {
            Assert.AreEqual(text, copy[file], $"{file}: renew the copy with 'selvage init'.");
        }
    }
}
