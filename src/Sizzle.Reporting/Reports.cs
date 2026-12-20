using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Sizzle.Evidence;

namespace Sizzle.Reporting;

/// <summary>
/// Darstellungen des Freigabeberichts (LS-46). Alle Formate entstehen aus demselben
/// <see cref="ResultDocument"/>; keines enthaelt eine eigene Entscheidung. Jede Zeile nennt
/// Regel, Status, Ebene, Ursache und, soweit vorhanden, Artefakt und naechsten Schritt.
/// </summary>
public static class Reports
{
    public static string StatusLabel(ResultStatus status) => status switch
    {
        ResultStatus.Proven => "Proven",
        ResultStatus.Refuted => "Refuted",
        ResultStatus.Unknown => "Unknown",
        ResultStatus.Unsupported => "Unsupported",
        _ => "Error",
    };

    public static string LevelLabel(EvidenceLevel level) => level switch
    {
        EvidenceLevel.Model => "Modell",
        EvidenceLevel.Cil => "CIL",
        EvidenceLevel.CilRefinement => "CIL mit Uebergangssatz",
        _ => "keine",
    };

    public static string NextStep(RuleResult r) => r.Status switch
    {
        ResultStatus.Proven => "",
        ResultStatus.Refuted => "Implementierung oder Vertrag korrigieren; der Gegenfall ist auf der DLL reproduzierbar.",
        ResultStatus.Unknown => "Beweis ergaenzen oder Zeitbudget pruefen; ohne Nachweis keine Freigabe.",
        ResultStatus.Unsupported => "Kernmethode in das freigegebene Profil bringen oder eine reine Kernmethode abtrennen.",
        _ => r.Code switch
        {
            Codes.MissingResult => "Pruefung fuer diese Regel ausfuehren; ein fehlendes Ergebnis ist ein Fehler.",
            Codes.SubjectMismatch => "Dieselbe DLL pruefen, die ausgeliefert wird, und den Nachweis neu erzeugen.",
            Codes.ContractMismatch or Codes.StatementMismatch => "Aenderung der Aussage fachlich freigeben und den Katalog aktualisieren, oder den Vertrag zuruecksetzen.",
            Codes.ToolchainMismatch => "'sizzle doctor' ausfuehren und den festgelegten Werkzeugstand herstellen.",
            Codes.AxiomNotAllowed => "Beweis ohne zusaetzliche Axiome fuehren.",
            Codes.WitnessMissing => "Einen zulaessigen Fachfall in den Katalog aufnehmen oder die Vorbedingung korrigieren.",
            _ => "Ursache beheben und die Pruefung wiederholen.",
        },
    };

    public static string Console(ResultDocument doc)
    {
        var sb = new StringBuilder();
        sb.Append("Sizzle · Profil ").Append(doc.Profile).Append(" · Katalog ").Append(doc.CatalogVersion).Append('\n');
        foreach (var r in doc.Results)
        {
            sb.Append("  ").Append(r.Rule.PadRight(6)).Append(StatusLabel(r.Status).PadRight(12));
            sb.Append(r.Status == ResultStatus.Proven ? LevelLabel(r.Level) : r.Code).Append("  ").Append(r.Reason).Append('\n');
            if (r.Counterexample is { } c)
            {
                sb.Append("        Gegenfall: (").Append(string.Join(", ", c.Args)).Append(") -> ").Append(c.Actual);
                if (c.Expected is not null)
                {
                    sb.Append(", erwartet ").Append(c.Expected);
                }

                sb.Append('\n');
            }

            if (r.SourceFile is not null)
            {
                sb.Append("        Stelle: ").Append(r.SourceFile).Append(r.SourceLine is { } l ? ":" + l : "").Append('\n');
            }

            var next = NextStep(r);
            if (next.Length > 0)
            {
                sb.Append("        Naechster Schritt: ").Append(next).Append('\n');
            }
        }

        foreach (var problem in doc.Problems)
        {
            sb.Append("  Hinweis: ").Append(problem).Append('\n');
        }

        var proven = doc.Results.Count(r => r.Status == ResultStatus.Proven);
        sb.Append(doc.Released
            ? $"Freigabe: ja. {proven} von {doc.Results.Count} Pflichtregeln nachgewiesen."
            : $"Freigabe: NEIN (Code {doc.ExitCode}). {proven} von {doc.Results.Count} Pflichtregeln nachgewiesen.").Append('\n');
        return sb.ToString();
    }

    public static string Markdown(ResultDocument doc)
    {
        var sb = new StringBuilder();
        sb.Append("# Sizzle-Nachweisbericht\n\n");
        sb.Append("Profil `").Append(doc.Profile).Append("`, Katalog `").Append(doc.CatalogVersion).Append("`. ");
        sb.Append(doc.Released ? "**Freigabe: ja.**" : $"**Freigabe: nein** (Rueckgabecode {doc.ExitCode}).").Append("\n\n");
        sb.Append("Ein gruener Eintrag bedeutet: Der genannte Satz ist fuer die genannte DLL geprueft. Er sagt nichts ueber Methoden, Profile oder Umgebungen ausserhalb dieser Zeile.\n\n");
        sb.Append("| Regel | Titel | Status | Ebene | Code | Ursache |\n|---|---|---|---|---|---|\n");
        foreach (var r in doc.Results)
        {
            sb.Append("| ").Append(r.Rule).Append(" | ").Append(Cell(r.Title ?? "")).Append(" | ").Append(StatusLabel(r.Status)).Append(" | ")
              .Append(LevelLabel(r.Level)).Append(" | ").Append(r.Code).Append(" | ").Append(Cell(r.Reason)).Append(" |\n");
        }

        foreach (var r in doc.Results)
        {
            sb.Append("\n## ").Append(r.Rule).Append(" · ").Append(StatusLabel(r.Status)).Append("\n\n");
            if (r.Subject is { } s)
            {
                sb.Append("- Methode: `").Append(s.Signature).Append("`\n");
                sb.Append("- Assembly: `").Append(s.AssemblyName).Append("`, SHA-256 `").Append(s.AssemblySha256).Append("`, ").Append(s.TargetFramework).Append('/').Append(s.Configuration).Append('\n');
            }

            if (r.Theorem is not null)
            {
                sb.Append("- Satz: `").Append(r.Theorem).Append("`\n");
            }

            if (r.Axioms.Count > 0)
            {
                sb.Append("- Axiome: ").Append(string.Join(", ", r.Axioms.Select(a => "`" + a + "`"))).Append('\n');
            }

            if (r.Binding.Count > 0)
            {
                var trusted = r.Binding.Where(b => b.Status != "verified").Select(b => b.Id).ToList();
                sb.Append("- Bindungstatsachen des Pruefwerkzeugs: ").Append(r.Binding.Count).Append(", davon nicht maschinell vertieft geprueft: ")
                  .Append(trusted.Count == 0 ? "keine" : string.Join(", ", trusted)).Append('\n');
            }

            if (r.Counterexample is { } c)
            {
                sb.Append("- Gegenfall: Eingabe `(").Append(string.Join(", ", c.Args)).Append(")`, DLL liefert `").Append(c.Actual).Append('`');
                sb.Append(c.Expected is null ? "" : ", erwartet `" + c.Expected + "`").Append(" (Quelle: ").Append(c.Source).Append(")\n");
            }

            if (r.Tool is { } t)
            {
                sb.Append("- Werkzeuge: LeanCIL `").Append(t.LeanCilRevision).Append("`, `").Append(t.LeanToolchain).Append("`, Sizzle ").Append(t.SizzleVersion).Append('\n');
            }

            if (r.Evidence is not null)
            {
                sb.Append("- Nachweisartefakt: `").Append(r.Evidence).Append("`\n");
            }

            var next = NextStep(r);
            if (next.Length > 0)
            {
                sb.Append("- Naechster Schritt: ").Append(next).Append('\n');
            }
        }

        return sb.ToString();
    }

    /// <summary>SARIF 2.1.0 fuer Code-Scanning-Oberflaechen. Nur nicht bewiesene Regeln erzeugen Ergebnisse.</summary>
    public static string Sarif(ResultDocument doc, string toolVersion)
    {
        var results = new JsonArray();
        var rules = new JsonArray();
        foreach (var code in doc.Results.Where(r => r.Status != ResultStatus.Proven).Select(r => r.Code).Distinct().Order(StringComparer.Ordinal))
        {
            rules.Add(new JsonObject { ["id"] = code });
        }

        foreach (var r in doc.Results.Where(r => r.Status != ResultStatus.Proven))
        {
            var result = new JsonObject
            {
                ["ruleId"] = r.Code,
                ["level"] = r.Status is ResultStatus.Unknown or ResultStatus.Unsupported ? "warning" : "error",
                ["message"] = new JsonObject { ["text"] = $"{r.Rule}: {StatusLabel(r.Status)}. {r.Reason}" },
                ["properties"] = new JsonObject { ["rule"] = r.Rule, ["profile"] = r.Profile, ["status"] = StatusLabel(r.Status) },
            };
            if (r.SourceFile is not null)
            {
                result["locations"] = new JsonArray(new JsonObject
                {
                    ["physicalLocation"] = new JsonObject
                    {
                        ["artifactLocation"] = new JsonObject { ["uri"] = r.SourceFile },
                        ["region"] = new JsonObject { ["startLine"] = r.SourceLine ?? 1 },
                    },
                });
            }

            results.Add(result);
        }

        var root = new JsonObject
        {
            ["$schema"] = "https://json.schemastore.org/sarif-2.1.0.json",
            ["version"] = "2.1.0",
            ["runs"] = new JsonArray(new JsonObject
            {
                ["tool"] = new JsonObject { ["driver"] = new JsonObject { ["name"] = "Sizzle", ["version"] = toolVersion, ["rules"] = rules } },
                ["results"] = results,
            }),
        };
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true, NewLine = "\n" }) + "\n";
    }

    private static string Cell(string text) => text.Replace("|", "\\|").Replace("\n", " ");
}
