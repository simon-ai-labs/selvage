using System.Text;
using System.Text.RegularExpressions;

namespace Selvage.Cli.Pipeline;

public sealed record PolicyViolation(string File, int Line, string Message);

/// <summary>
/// Source rules for proof modules (LS-21). The hull theorem is checked in a file that
/// imports the candidate module. A module that redefines syntax, notation or instances for
/// literals there could reinterpret the required type before the kernel sees it. Such declarations
/// are therefore forbidden outside the reviewed library <c>Selvage/</c>; axioms,
/// <c>sorry</c> and unsafe evaluation are forbidden everywhere. The axiom check of the
/// release decision remains in place independently of this.
/// </summary>
public static partial class ProofPolicy
{
    [GeneratedRegex(@"^\s*(?:@\[[^\]]*\]\s*)*(?:private\s+|protected\s+|local\s+|scoped\s+|noncomputable\s+|partial\s+)*(axiom|unsafe|macro|macro_rules|syntax|elab|elab_rules|notation|infix|infixl|infixr|prefix|postfix|declare_syntax_cat|binder_predicate|initialize|builtin_initialize)\b")]
    private static partial Regex ForbiddenDeclaration();

    [GeneratedRegex(@"\b(sorry|native_decide|implemented_by|extern|unsafeCast|ofReduceBool|reduceBool|run_cmd|run_elab|run_meta)\b|#eval\b|#reduce\b|#exit\b|@\[\s*(?:macro|term_elab|command_elab|tactic|default_instance|app_unexpander|csimp|export)\b")]
    private static partial Regex ForbiddenAnywhere();

    [GeneratedRegex(@"\b(?:instance|deriving\s+instance)\b[^\n]*\b(OfNat|OfScientific|Coe|CoeFun|CoeSort|CoeDep|CoeTail|CoeHead|NatCast|IntCast)\b")]
    private static partial Regex ForbiddenInstance();

    /// <summary>Syntax extensions are allowed only in the reviewed core library.</summary>
    public static bool IsReviewedLibrary(string relativePath)
        => relativePath.StartsWith("Selvage/", StringComparison.Ordinal) || relativePath == "Selvage.lean";

    public static bool IsProofSource(string relativePath)
        => !relativePath.StartsWith(".lake/", StringComparison.Ordinal)
            && !relativePath.StartsWith("SelvageGenerated/", StringComparison.Ordinal)
            && (relativePath.EndsWith(".lean", StringComparison.Ordinal) || relativePath is "lakefile.toml" or "lean-toolchain" or "lake-manifest.json");

    /// <summary>
    /// The violations in the files that are reachable from the given modules via <c>import</c>.
    /// A file that the proof of a rule does not import cannot influence it.
    /// </summary>
    public static IReadOnlyList<PolicyViolation> Relevant(IReadOnlyList<PolicyViolation> violations, string proofRoot, IEnumerable<string?> modules)
    {
        if (violations.Count == 0)
        {
            return violations;
        }

        var reached = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>(modules.Where(m => !string.IsNullOrEmpty(m))!);
        while (queue.Count > 0)
        {
            var module = queue.Dequeue();
            var relative = module.Replace('.', '/') + ".lean";
            var path = Path.Combine(proofRoot, relative);
            if (!reached.Add(relative) || !File.Exists(path))
            {
                continue;
            }

            // nosemgrep: csharp.lang.security.filesystem.unsafe-path-combine.unsafe-path-combine - dots become separators, so no parent directory; only read
            foreach (var line in File.ReadLines(path))
            {
                var trimmed = line.Trim();
                if (trimmed.StartsWith("import ", StringComparison.Ordinal))
                {
                    foreach (var imported in trimmed[7..].Split(' ', StringSplitOptions.RemoveEmptyEntries))
                    {
                        queue.Enqueue(imported);
                    }
                }
            }
        }

        return violations.Where(v => reached.Contains(v.File.Replace('\\', '/'))).ToList();
    }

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
        var violations = new List<PolicyViolation>();
        var reviewed = IsReviewedLibrary(relativePath);
        var lines = StripCommentsAndStrings(source).Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var anywhere = ForbiddenAnywhere().Match(line);
            if (anywhere.Success)
            {
                violations.Add(new PolicyViolation(relativePath, i + 1, $"'{anywhere.Value.Trim()}' is not allowed in proof modules."));
            }

            var declaration = ForbiddenDeclaration().Match(line);
            if (declaration.Success)
            {
                var word = declaration.Groups[1].Value;
                if (word is "axiom" or "unsafe" or "initialize" or "builtin_initialize" || !reviewed)
                {
                    violations.Add(new PolicyViolation(relativePath, i + 1, $"The declaration '{word}' is not allowed in proof modules."));
                }
            }

            if (!reviewed && ForbiddenInstance().IsMatch(line))
            {
                violations.Add(new PolicyViolation(relativePath, i + 1, "Instances for literals or coercions are not allowed in proof modules."));
            }
        }

        return violations;
    }

    /// <summary>Replaces comments and strings with spaces; line breaks are preserved.</summary>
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
                depth = 1;
                sb.Append("  ");
                i++;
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
}
