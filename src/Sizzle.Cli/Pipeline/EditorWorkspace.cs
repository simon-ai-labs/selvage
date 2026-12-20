using System.Text;
using Sizzle.Backend.LeanCil;
using Sizzle.Evidence;
using Sizzle.Frontend.Emit;

namespace Sizzle.Cli.Pipeline;

/// <summary>
/// Macht die Beweise im Editor bearbeitbar. Je Regel stellt LeanCIL die Instruktionen der Methode
/// als Modul <c>Extracted.KEY</c> im Lean-Paket bereit; die Beweisdatei importiert dieses Modul und
/// zeigt damit im Editor Ziele und Fehler. Fehlt die Beweisdatei einer Vertragsregel, entsteht ein
/// Geruest mit dem Vertrag und einem offenen <c>sorry</c>.
/// Nichts davon ist ein Nachweis: den liefert nur die Pruefung.
/// </summary>
public static class EditorWorkspace
{
    public static async Task<int> RefreshAsync(VerifyOptions o, Catalog catalog, BoundContracts contracts, LeanCilClient client, CancellationToken ct)
    {
        var problems = 0;
        var done = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (rule, _) in CatalogLoader.RequiredSet(catalog, o.Profile))
        {
            // Mehrere Regeln derselben Methode teilen sich Beweisdatei und Editor-Modul.
            if (!done.Add(rule.Target.Signature + "|" + rule.Proof.Module))
            {
                continue;
            }

            if (!o.Assemblies.TryGetValue(rule.Target.Assembly, out var assembly) || !File.Exists(assembly))
            {
                continue; // Die Pruefung meldet die fehlende DLL an der Regel.
            }

            var proofFile = Path.Combine(o.ProofRoot, Path.Combine(rule.Proof.Module.Split('.')) + ".lean");
            var created = false;
            if (!File.Exists(proofFile))
            {
                // Ohne Beweisdatei beweist Sizzle selbst; ein Geruest entsteht nur auf Wunsch.
                if (!o.Scaffold || rule.Statement.Kind != "contract" || !contracts.Rules.TryGetValue(rule.Id, out var bound))
                {
                    continue;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(proofFile)!);
                await File.WriteAllTextAsync(proofFile, Skeleton(rule, LeanEmitter.Contract(bound)), new UTF8Encoding(false), ct).ConfigureAwait(false);
                created = true;
            }

            var theorem = rule.Statement.Kind == "contract" ? rule.Proof.Theorem : null;
            var call = await client.WorkspaceAsync(assembly, rule.Target.Signature, proofFile, o.ProofRoot, theorem, ct).ConfigureAwait(false);
            if (call.Value is not { } module)
            {
                problems++;
                o.Out.WriteLine(Line(o, proofFile, "warning", "SZ1102", $"Editor-Modul fuer Regel {rule.Id} nicht bereitgestellt: {call.Diagnostic}"));
                continue;
            }

            var text = await File.ReadAllTextAsync(proofFile, ct).ConfigureAwait(false);
            var lines = text.Split('\n');
            var index = Array.FindIndex(lines, l => l.TrimEnd('\r') == "import Extracted");
            if (created && index >= 0)
            {
                lines[index] = "import " + module;
                await File.WriteAllTextAsync(proofFile, string.Join('\n', lines), new UTF8Encoding(false), ct).ConfigureAwait(false);
                o.Out.WriteLine(Line(o, proofFile, "warning", "SZ1103", $"Beweisgeruest fuer Regel {rule.Id} angelegt. Der Beweis ist offen (sorry)."));
            }
            else if (index >= 0)
            {
                o.Out.WriteLine(Line(o, proofFile, "warning", "SZ1104", $"Fuer Ziele im Editor 'import Extracted' durch 'import {module}' ersetzen.", index + 1));
            }
            else if (!text.Contains("import " + module, StringComparison.Ordinal) && o.Format != "msbuild")
            {
                o.Out.WriteLine($"  {rule.Id}: Editor-Modul {module}");
            }
        }

        return problems;
    }

    private static string Line(VerifyOptions o, string file, string severity, string code, string message, int line = 1)
        => o.Format == "msbuild" ? $"{Path.GetFullPath(file)}({line},1): {severity} {code}: {message}" : $"  {message} ({file})";

    private static string Skeleton(CatalogRule rule, string contract)
    {
        var sb = new StringBuilder();
        sb.Append("import Extracted\n");
        sb.Append("import CIL.Verification\n");
        sb.Append("import CIL.Safety.SymbolicExecution\n");
        sb.Append("import CIL.Safety.LoopObligations\n");
        sb.Append("import Sizzle.Tactics\n\n");
        sb.Append("/-!\n");
        sb.Append($"# {rule.Id} · {rule.Title}\n\n");
        sb.Append($"Methode: `{rule.Target.Signature}`\n\n");
        sb.Append("Angelegt von Sizzle. `Extracted.program` sind die Instruktionen der gebauten DLL.\n");
        sb.Append("Vorlagen fuer das Vorgehen: die Beweise der Beispiele und der Skill `sizzle-proof`.\n");
        sb.Append("-/\n\n");
        sb.Append("open CIL.Safety\nopen CIL (W32 W64)\nopen Sizzle\n\n");
        sb.Append($"namespace {rule.Proof.Module}\n\n");
        sb.Append("/-- Der Vertrag, wie er an der Methode steht. Nicht aendern: weicht er ab, gilt der Beweis nicht. -/\n");
        sb.Append(contract.Replace("def contract : Sizzle.Contract where", "def contract : Contract where", StringComparison.Ordinal));
        sb.Append('\n');
        sb.Append($"/-- Der Vertrag {rule.Id} gilt fuer die extrahierte Methode. -/\n");
        var name = rule.Proof.Theorem[(rule.Proof.Module.Length + 1)..];
        sb.Append($"theorem {name} : contract.Obligation Extracted.program 0 := by\n");
        sb.Append("  sorry\n\n");
        sb.Append($"end {rule.Proof.Module}\n");
        return sb.ToString();
    }
}
