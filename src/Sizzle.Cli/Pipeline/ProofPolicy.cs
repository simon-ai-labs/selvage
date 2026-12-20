using System.Text;
using System.Text.RegularExpressions;

namespace Sizzle.Cli.Pipeline;

public sealed record PolicyViolation(string File, int Line, string Message);

/// <summary>
/// Quelltextregeln fuer Beweismodule (LS-21). Der Huellsatz wird in einer Datei geprueft, die
/// das Kandidatenmodul importiert. Ein Modul, das dort Syntax, Notation oder Instanzen fuer
/// Literale umdefiniert, koennte den Solltyp vor dem Kernel umdeuten. Solche Deklarationen sind
/// deshalb ausserhalb der begutachteten Bibliothek <c>Sizzle/</c> verboten; Axiome,
/// <c>sorry</c> und unsichere Auswertung sind ueberall verboten. Die Axiompruefung von LeanCIL
/// bleibt davon unabhaengig bestehen.
/// </summary>
public static partial class ProofPolicy
{
    [GeneratedRegex(@"^\s*(?:@\[[^\]]*\]\s*)*(?:private\s+|protected\s+|local\s+|scoped\s+|noncomputable\s+|partial\s+)*(axiom|unsafe|macro|macro_rules|syntax|elab|elab_rules|notation|infix|infixl|infixr|prefix|postfix|declare_syntax_cat|binder_predicate|initialize|builtin_initialize)\b")]
    private static partial Regex ForbiddenDeclaration();

    [GeneratedRegex(@"\b(sorry|native_decide|implemented_by|extern|unsafeCast|ofReduceBool|reduceBool|run_cmd|run_elab|run_meta)\b|#eval\b|#reduce\b|#exit\b|@\[\s*(?:macro|term_elab|command_elab|tactic|default_instance|app_unexpander|csimp|export)\b")]
    private static partial Regex ForbiddenAnywhere();

    [GeneratedRegex(@"\b(?:instance|deriving\s+instance)\b[^\n]*\b(OfNat|OfScientific|Coe|CoeFun|CoeSort|CoeDep|CoeTail|CoeHead|NatCast|IntCast)\b")]
    private static partial Regex ForbiddenInstance();

    /// <summary>Syntaxerweiterungen sind nur in der begutachteten Kernbibliothek erlaubt.</summary>
    public static bool IsReviewedLibrary(string relativePath)
        => relativePath.StartsWith("Sizzle/", StringComparison.Ordinal) || relativePath == "Sizzle.lean";

    public static bool IsProofSource(string relativePath)
        => !relativePath.StartsWith(".lake/", StringComparison.Ordinal)
            && !relativePath.StartsWith("SizzleGenerated/", StringComparison.Ordinal)
            && (relativePath.EndsWith(".lean", StringComparison.Ordinal) || relativePath is "lakefile.toml" or "lean-toolchain" or "lake-manifest.json");

    /// <summary>
    /// Die Verstoesse in den Dateien, die von den genannten Modulen aus ueber <c>import</c> erreichbar
    /// sind. Eine Datei, die der Beweis einer Regel nicht importiert, kann ihn nicht beeinflussen.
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
                violations.Add(new PolicyViolation(relativePath, i + 1, $"'{anywhere.Value.Trim()}' ist in Beweismodulen nicht zugelassen."));
            }

            var declaration = ForbiddenDeclaration().Match(line);
            if (declaration.Success)
            {
                var word = declaration.Groups[1].Value;
                if (word is "axiom" or "unsafe" or "initialize" or "builtin_initialize" || !reviewed)
                {
                    violations.Add(new PolicyViolation(relativePath, i + 1, $"Die Deklaration '{word}' ist in Beweismodulen nicht zugelassen."));
                }
            }

            if (!reviewed && ForbiddenInstance().IsMatch(line))
            {
                violations.Add(new PolicyViolation(relativePath, i + 1, "Instanzen fuer Literale oder Umwandlungen sind in Beweismodulen nicht zugelassen."));
            }
        }

        return violations;
    }

    /// <summary>Ersetzt Kommentare und Zeichenketten durch Leerzeichen; Zeilenumbrueche bleiben erhalten.</summary>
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
