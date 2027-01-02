namespace Selvage.Cli.Pipeline;

/// <summary>
/// The optimised form of a build without <c>Optimize</c> (ADR-41): the same command line of the compiler with a few options changed. The build compiles it once more
/// with what <see cref="ResponseFile"/> makes, and the contract is read with <see cref="Arguments"/> itself, so both are always the same command line.
/// </summary>
public static class OptimisedForm
{
    /// <summary>The value of <c>form</c> in the compiler inputs of a build whose own DLL is verified.</summary>
    private const string Build = "build";

    /// <summary>The value for one whose optimised form is verified, with the symbol that the form has in place of DEBUG behind a colon, if any.</summary>
    private const string Optimised = "optimised";

    private const string Debug = "DEBUG";

    /// <summary>
    /// The options that are taken away: those that are set anew below, those that write another file, and those that make an error of a warning. The compilation of the build
    /// has shown every warning already.
    /// </summary>
    private static readonly HashSet<string> Replaced = new(StringComparer.OrdinalIgnoreCase)
    {
        "optimize", "o", "debug", "define", "d", "out", "pdb", "generatedfilesout", "refout", "doc", "errorlog", "warnaserror", "warn", "w", "skipanalyzers",
    };

    /// <summary>
    /// CS8784 and CS8785: a source generator failed, and what it would have written is missing. For the compiler that is a warning, but the rules in the missing files would be gone, so it is an error
    /// here as in the compilation of every verified build (Selvage.Capture.targets). Level 0 would hide these two as well, whatever else is said about them, so the other warnings of the compiler are switched off one by one.
    /// </summary>
    private static readonly string[] Warnings =
        ["/warn:1", "/nowarn:" + string.Join(',', Enumerable.Range(1, 9999).Where(n => n is not (8784 or 8785))), "/warnaserror+:CS8784,CS8785"];

    private static readonly string[] GeneratorFailures = ["CS8784", "CS8785"];

    /// <summary>Whether the value says that the optimised form is verified, and with which further symbol; a problem if it says neither this nor that.</summary>
    public static (bool Applies, string? Symbol, string? Problem) Read(string value) => value.Split(':', 2) switch
    {
        [Build] => (false, null, null),
        [Optimised] => (true, null, null),
        [Optimised, var symbol] when SyntaxFacts.IsValidIdentifier(symbol) => (true, symbol, null),
        _ => (false, null, $"name the unknown form '{value}'. They come from another version of Selvage; build the project anew"),
    };

    /// <summary>
    /// The arguments of the optimised form. The order of the Csc task stays: options, sources, response files. An option of a response file comes last and wins, so
    /// the caller asks with <see cref="Problem"/> what the compiler makes of all of them.
    /// </summary>
    /// <param name="arguments">The command line of the build, as one call of the Csc task made it.</param>
    /// <param name="output">The DLL that the optimised form is written to. Its PDB goes next to it.</param>
    /// <param name="generatedDirectory">Where the source generators of this compilation write their files.</param>
    /// <param name="symbol">A symbol that the form has in addition, or null.</param>
    public static IReadOnlyList<string> Arguments(IReadOnlyList<string> arguments, string output, string generatedDirectory, string? symbol)
    {
        var symbols = arguments.Where(a => Option(a) is "define" or "d").SelectMany(a => a[(a.IndexOf(':', StringComparison.Ordinal) + 1)..].Replace("\"", "", StringComparison.Ordinal).Split([';', ',']))
            .Select(s => s.Trim()).Where(s => s.Length > 0 && s != Debug).Concat(symbol is null ? [] : [symbol]).Distinct(StringComparer.Ordinal).ToList();
        var rest = arguments.Where(a => Option(a) is not { } option || !Replaced.Contains(option)).ToList();
        var first = rest.FindIndex(a => CompilationInputs.IsSource(a) || a.StartsWith('@'));
        List<string> own =
        [
            "/optimize+", "/debug-", "/debug:portable", "/out:" + output, "/pdb:" + Path.ChangeExtension(output, ".pdb"), "/generatedfilesout:" + generatedDirectory,
            .. Warnings, "/skipanalyzers+", .. symbols.Count == 0 ? Array.Empty<string>() : ["/define:" + string.Join(';', symbols)],
        ];
        rest.InsertRange(first < 0 ? rest.Count : first, own);
        return rest;
    }

    /// <summary>
    /// Whether the compiler would do its work although a source generator fails. The build sets the two diagnostics as errors, but what stands behind that, such as a response file, wins. The parser
    /// of the compiler says what is left of it; an <c>.editorconfig</c> does not change an error that the command line names.
    /// </summary>
    public static bool HidesFailedGenerators(CSharpCompilationOptions options)
        => options.WarningLevel < 1 || !GeneratorFailures.All(id => options.SpecificDiagnosticOptions.GetValueOrDefault(id, options.GeneralDiagnosticOption) == ReportDiagnostic.Error);

    /// <summary>What a response file of the project makes of the form, as the end of a sentence; null if it is optimised, without DEBUG and with a PDB that can be read.</summary>
    public static string? Problem(CSharpCommandLineArguments compiler)
        => compiler.CompilationOptions.OptimizationLevel != OptimizationLevel.Release ? "switches the optimisation off"
            : compiler.ParseOptions.PreprocessorSymbolNames.Contains(Debug, StringComparer.Ordinal) ? "defines the symbol DEBUG"
            : !compiler.EmitPdb || compiler.EmitOptions.DebugInformationFormat == DebugInformationFormat.Pdb ? "asks for another PDB than a portable one"
            : null;

    /// <summary>
    /// The lines of a response file with these arguments. <c>/noconfig</c> is left out: the compiler takes it only from its command line. A problem if one of
    /// them cannot be written so that the compiler reads it back as it is.
    /// </summary>
    public static (IReadOnlyList<string> Lines, string? Problem) ResponseFile(IEnumerable<string> arguments)
    {
        var lines = new List<string>();
        foreach (var argument in arguments.Where(a => Option(a) != "noconfig"))
        {
            if (new[] { argument, $"\"{argument}\"" }.FirstOrDefault(l => CommandLineParser.SplitCommandLineIntoArguments(l, removeHashComments: true).SequenceEqual([argument], StringComparer.Ordinal)) is not { } line)
            {
                return ([], $"The option '{argument}' of the compiler cannot be written into a response file.");
            }

            lines.Add(line);
        }

        return (lines, null);
    }

    /// <summary>The name of an option in small letters, without its value and the plus or minus at its end; null for a source file and a response file.</summary>
    private static string? Option(string argument)
        => argument.StartsWith('@') || CompilationInputs.IsSource(argument) ? null
            : argument[1..].Split(':', 2)[0].TrimEnd('+', '-').ToLowerInvariant();
}
