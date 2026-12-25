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
        var sb = new StringBuilder(source.Length);
        var depth = 0;
        for (var i = 0; i < source.Length; i++)
        {
            var c = source[i];
            var next = i + 1 < source.Length ? source[i + 1] : '\0';
            if (depth > 0)
            {
                if (c == '/' && next == '-')
                {
                    depth++;
                    sb.Append("  ");
                    i++;
                }
                else if (c == '-' && next == '/')
                {
                    depth--;
                    sb.Append("  ");
                    i++;
                }
                else
                {
                    sb.Append(c == '\n' ? '\n' : ' ');
                }

                continue;
            }

            if (c == '/' && next == '-')
            {
                // For Lean "/--" is one word that opens a comment, so "/--/" is not a complete one. Inside a comment it is.
                var opening = source.AsSpan(i).StartsWith("/--") ? 3 : 2;
                depth = 1;
                sb.Append(' ', opening);
                i += opening - 1;
            }
            else if (c == '-' && next == '-')
            {
                while (i < source.Length && source[i] != '\n')
                {
                    sb.Append(' ');
                    i++;
                }

                if (i < source.Length)
                {
                    sb.Append('\n');
                }
            }
            else if (c == '«' && source.IndexOf('»', i) is var close and > 0)
            {
                sb.Append(source, i, close + 1 - i);
                i = close;
            }
            else if (c is '\'' or 'r' && !AfterName(sb) && LiteralEnd(source, i) is var end and > 0)
            {
                foreach (var hidden in source.AsSpan(i, end - i))
                {
                    sb.Append(hidden == '\n' ? '\n' : ' ');
                }

                i = end - 1;
            }
            else if (c == '"')
            {
                sb.Append(' ');
                i++;
                while (i < source.Length && source[i] != '"')
                {
                    if (source[i] == '\\')
                    {
                        sb.Append(' ');
                        i++;
                    }

                    if (i < source.Length)
                    {
                        sb.Append(source[i] == '\n' ? '\n' : ' ');
                        i++;
                    }
                }

                sb.Append(' ');
            }
            else
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }

    /// <summary>Whether the next character belongs to a name, as the one in <c>h'</c> does.</summary>
    private static bool AfterName(StringBuilder code)
        => code.Length > 0 && (char.IsLetter(code[^1]) || char.IsNumber(code[^1]) || code[^1] is '_' or '\'' or '!' or '?');

    /// <summary>The position after the character or raw string that begins here, or 0 if none does.</summary>
    private static int LiteralEnd(string source, int start)
    {
        if (source[start] == '\'')
        {
            var last = start + (source.AsSpan(start + 1).StartsWith("\\") ? 3 : 2);
            return last < source.Length && source[last] == '\'' ? last + 1 : 0;
        }

        var quote = start + 1;
        while (quote < source.Length && source[quote] == '#')
        {
            quote++;
        }

        if (quote == source.Length || source[quote] != '"')
        {
            return 0;
        }

        var close = "\"" + source[(start + 1)..quote];
        var end = source.IndexOf(close, quote + 1, StringComparison.Ordinal);
        return end < 0 ? source.Length : end + close.Length;
    }
}
