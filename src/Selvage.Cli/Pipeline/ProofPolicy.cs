namespace Selvage.Cli.Pipeline;

public sealed record PolicyViolation(string File, int Line, string Message);

/// <summary>
/// Source rules for the Lean files in the directory of the proofs (LS-21). Each violation ends the run before anything is proven.
/// Axioms, <c>sorry</c>, unsafe evaluation and the options of Lean below <c>debug.</c>, one of which adds a theorem without asking the
/// kernel, are forbidden everywhere, also in the library <c>Selvage/</c>. New syntax and instances for literals could reinterpret a
/// required type before the kernel sees it, so they are forbidden outside the library, whose tactics need them.
/// The axiom check of the release decision remains in place independently of this.
/// </summary>
public static partial class ProofPolicy
{
    [GeneratedRegex(@"^\s*(?:@\[[^\]]*\]\s*)*(?:private\s+|protected\s+|local\s+|scoped\s+|noncomputable\s+|partial\s+)*(macro|macro_rules|syntax|elab|elab_rules|notation|infix|infixl|infixr|prefix|postfix|declare_syntax_cat|binder_predicate)\b")]
    private static partial Regex ForbiddenDeclaration();

    /// <summary>
    /// Asked about the whole file: Lean reads a command on two lines like one on a single line, and two commands may share a line. A word
    /// also begins right after a number, and a quoted name right after a word.
    /// </summary>
    [GeneratedRegex(@"(?:\b|(?<=\b[0-9]\w*))(?:(?<declaration>axiom|unsafe|initialize|builtin_initialize)\b|(sorry|native_decide|implemented_by|extern|unsafeCast|ofReduceBool|reduceBool|run_cmd|run_elab|run_meta)\b|set_option(?:\s+«?|«)debug\b)|#eval\b|#reduce\b|#exit\b|@\[\s*(?:macro|term_elab|command_elab|tactic|default_instance|app_unexpander|csimp|export)\b")]
    private static partial Regex ForbiddenAnywhere();

    [GeneratedRegex(@"\b(?:instance|deriving\s+instance)\b[^\n]*\b(OfNat|OfScientific|Coe|CoeFun|CoeSort|CoeDep|CoeTail|CoeHead|NatCast|IntCast)\b")]
    private static partial Regex ForbiddenInstance();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Blanks();

    /// <summary>Syntax extensions are allowed only in the reviewed core library.</summary>
    public static bool IsReviewedLibrary(string relativePath)
        => relativePath.StartsWith("Selvage/", StringComparison.Ordinal) || relativePath == "Selvage.lean";

    public static bool IsProofSource(string relativePath)
        => !relativePath.StartsWith(".lake/", StringComparison.Ordinal)
            && !relativePath.StartsWith("SelvageGenerated/", StringComparison.Ordinal)
            && (relativePath.EndsWith(".lean", StringComparison.Ordinal) || relativePath is "lakefile.toml" or "lean-toolchain" or "lake-manifest.json");

    public static IReadOnlyList<PolicyViolation> Check(string proofRoot)
    {
        var violations = new List<PolicyViolation>();
        foreach (var file in Directory.EnumerateFiles(proofRoot, "*.lean", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var relative = Path.GetRelativePath(proofRoot, file).Replace('\\', '/');
            if (!IsProofSource(relative))
            {
                continue;
            }

            violations.AddRange(CheckSource(relative, File.ReadAllText(file)));
        }

        return violations;
    }

    public static IReadOnlyList<PolicyViolation> CheckSource(string relativePath, string source)
    {
        var code = StripCommentsAndStrings(source);
        var violations = ForbiddenAnywhere().Matches(code).Select(m => new PolicyViolation(relativePath, code.AsSpan(0, m.Index).Count('\n') + 1,
            m.Groups["declaration"].Success ? $"The declaration '{m.Value}' is not allowed in proof modules." : $"'{Blanks().Replace(m.Value, " ")}' is not allowed in proof modules.")).ToList();
        if (IsReviewedLibrary(relativePath))
        {
            return violations;
        }

        var lines = code.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var declaration = ForbiddenDeclaration().Match(lines[i]);
            if (declaration.Success)
            {
                violations.Add(new PolicyViolation(relativePath, i + 1, $"The declaration '{declaration.Groups[1].Value}' is not allowed in proof modules."));
            }

            if (ForbiddenInstance().IsMatch(lines[i]))
            {
                violations.Add(new PolicyViolation(relativePath, i + 1, "Instances for literals or coercions are not allowed in proof modules."));
            }
        }

        return violations.OrderBy(v => v.Line).ToList();
    }

    /// <summary>
    /// Replaces comments, strings and characters with spaces; line breaks are preserved. A quotation mark that opens no string, as in
    /// <c>'"'</c>, at the end of <c>r"\"</c> or in the quoted name <c>«"»</c>, must not be taken for one: it would hide the code after it.
    /// A quoted name stays as it is, because it can name what is forbidden.
    /// </summary>
    public static string StripCommentsAndStrings(string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var code = new StringBuilder(source.Length);
        for (var at = 0; at < source.Length;)
        {
            var (end, isCode) = LeanTokens.Next(source, at);
            foreach (var c in source.AsSpan(at, end - at))
            {
                code.Append(isCode || c == '\n' ? c : ' ');
            }

            at = end;
        }

        return code.ToString();
    }
}
