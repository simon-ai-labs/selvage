namespace Selvage.Reporting;

/// <summary>
/// Renderings of the release report (LS-46). All formats are produced from the same
/// <see cref="ResultDocument"/>; none contains a decision of its own. Every line names
/// rule, status, level, cause and, where present, artifact and next step.
/// </summary>
public static class Reports
{
    [Verify]
    public static string StatusLabel(ResultStatus status)
    {
        Spec.Ensures((string r) => (r == "Proven") == (status == ResultStatus.Proven));
        Spec.Ensures((string r) => status == ResultStatus.Proven || r == (status == ResultStatus.Refuted ? "Refuted" : status == ResultStatus.Unknown ? "Unknown"
            : status == ResultStatus.Unsupported ? "Unsupported" : "Error"));

        return status switch
        {
            ResultStatus.Proven => "Proven",
            ResultStatus.Refuted => "Refuted",
            ResultStatus.Unknown => "Unknown",
            ResultStatus.Unsupported => "Unsupported",
            _ => "Error",
        };
    }

    [Verify]
    public static string LevelLabel(EvidenceLevel level)
    {
        Spec.Ensures((string r) => (r == "CIL with refinement theorem") == (level == EvidenceLevel.CilRefinement) && (r == "CIL") == (level == EvidenceLevel.Cil));
        Spec.Ensures((string r) => (r == "Model") == (level == EvidenceLevel.Model) && (r == "none") == (level != EvidenceLevel.Model && level != EvidenceLevel.Cil && level != EvidenceLevel.CilRefinement));

        return level switch
        {
            EvidenceLevel.Model => "Model",
            EvidenceLevel.Cil => "CIL",
            EvidenceLevel.CilRefinement => "CIL with refinement theorem",
            _ => "none",
        };
    }

    public static string NextStep(RuleResult r) => r.Status switch
    {
        ResultStatus.Proven => "",
        ResultStatus.Refuted => $"Correct the implementation or the contract; the counterexample is reproducible on {Counterexample.Subject(r.OptimisedForm)}.",
        ResultStatus.Unknown => "Narrow Spec.Requires, split or simplify the clauses, or simplify the method; no release without a proof.",
        ResultStatus.Unsupported => "Bring the core method into the approved profile or split off a pure core method.",
        _ => r.Code switch
        {
            Codes.MissingResult => "Run the check for this rule; a missing result is an error.",
            Codes.SubjectMismatch => "Check the same DLL that is delivered and regenerate the evidence.",
            Codes.NativeCode => "Check and deliver the DLL as the compiler wrote it, without ReadyToRun; the runtime then compiles the IL that was proven.",
            Codes.RuntimeDiverges => "Remove what the method reads besides its input. If there is nothing of that kind, run the method on another version of the runtime and report the difference to its authors.",
            Codes.ContractMismatch or Codes.StatementMismatch => "Get business approval for the change to the statement and update the catalog, or revert the contract.",
            Codes.ToolchainMismatch => "Run 'selvage doctor' and restore the pinned toolchain state.",
            Codes.SecondKernel => "Repeat the check with --second-kernel. If the kernels still disagree, do not release and report the proof file to the authors of Selvage.",
            Codes.DefinitionsDiffer => "Look for what replaces the proof library: a changed lakefile or compiled file in the directory named with --proofs or SelvageProofs. Without that setting the library of this version is used. If nothing was changed, report it to the authors of Selvage.",
            Codes.NotApproved => "Let the person who answers for the rule read it and record it with 'selvage approve'.",
            Codes.AxiomNotAllowed => "Produce the proof without additional axioms.",
            Codes.WitnessMissing => "Add an admissible business case to the catalog or correct the precondition.",
            _ => "Fix the cause and repeat the check.",
        },
    };

    public static string Console(ResultDocument doc)
    {
        var sb = new StringBuilder();
        sb.Append("Selvage · profile ").Append(doc.Profile).Append(" · catalog ").Append(doc.CatalogVersion).Append('\n');
        // Ids are longer than any fixed column (PICK28665E08); the detail lines start below the status.
        var ruleWidth = ColumnWidth(doc.Results.Select(r => r.Rule), 6);
        var statusWidth = ColumnWidth(doc.Results.Select(r => StatusLabel(r.Status)), 12);
        var indent = new string(' ', 2 + ruleWidth);
        foreach (var r in doc.Results)
        {
            sb.Append("  ").Append(r.Rule.PadRight(ruleWidth)).Append(StatusLabel(r.Status).PadRight(statusWidth));
            sb.Append(r.Status == ResultStatus.Proven ? LevelLabel(r.Level) : r.Code).Append("  ").Append(r.Reason).Append('\n');
            Details(sb, r, indent);
        }

        foreach (var problem in doc.Problems)
        {
            sb.Append("  Error: ").Append(problem).Append('\n');
        }

        foreach (var note in doc.Notes)
        {
            sb.Append("  Note: ").Append(note).Append('\n');
        }

        var proven = doc.Results.Count(r => r.Status == ResultStatus.Proven);
        sb.Append(doc.Released
            ? $"Release: yes. {proven} of {doc.Results.Count} required rules proven."
            : $"Release: NO (code {doc.ExitCode}). {proven} of {doc.Results.Count} required rules proven.").Append('\n');
        return sb.ToString();
    }

    /// <summary>One rule for whoever is writing it. It is no report about the project and says so.</summary>
    public static string One(RuleResult r)
    {
        ArgumentNullException.ThrowIfNull(r);
        var sb = new StringBuilder();
        sb.Append(r.Title ?? r.Rule).Append("  ").Append(StatusLabel(r.Status)).Append('\n');
        if (r.Status != ResultStatus.Proven)
        {
            sb.Append("  ").Append(r.Code).Append("  ").Append(r.Reason).Append('\n');
        }

        Details(sb, r, "  ");
        return sb.Append("This holds for this method only. It is no release: run a Release build for the whole project.\n").ToString();
    }

    private static void Details(StringBuilder sb, RuleResult r, string indent)
    {
        foreach (var hint in r.Hints ?? [])
        {
            sb.Append(indent).Append("Hint ").Append(hint.Code).Append(": ").Append(hint.Place.File).Append(':').Append(hint.Place.Line).Append(": ").Append(hint.Text).Append('\n');
        }

        if (r.Counterexample is { } c)
        {
            sb.Append(indent).Append("Counterexample: (").Append(string.Join(", ", c.Args)).Append(") -> ").Append(c.Actual);
            if (c.Expected is not null)
            {
                sb.Append(", expected ").Append(c.Expected);
            }

            sb.Append('\n');
        }

        if (r.SourceFile is not null)
        {
            sb.Append(indent).Append("Location: ").Append(r.SourceFile).Append(r.SourceLine is { } l ? ":" + l : "").Append('\n');
        }

        var next = NextStep(r);
        if (next.Length > 0)
        {
            sb.Append(indent).Append("Next step: ").Append(next).Append('\n');
        }
    }

    public static string Markdown(ResultDocument doc)
    {
        var sb = new StringBuilder();
        sb.Append("# Selvage evidence report\n\n");
        sb.Append("Profile `").Append(doc.Profile).Append("`, catalog `").Append(doc.CatalogVersion).Append("`. ");
        sb.Append(doc.Released ? "**Release: yes.**" : $"**Release: no** (exit code {doc.ExitCode}).").Append("\n\n");
        sb.Append("A green entry means: the named theorem is checked for the named DLL. It says nothing about methods, profiles or environments outside this line.\n\n");
        sb.Append("| Rule | Title | Status | Level | Code | Cause |\n|---|---|---|---|---|---|\n");
        foreach (var r in doc.Results)
        {
            sb.Append("| ").Append(r.Rule).Append(" | ").Append(Cell(r.Title ?? "")).Append(" | ").Append(StatusLabel(r.Status)).Append(" | ")
              .Append(LevelLabel(r.Level)).Append(" | ").Append(r.Code).Append(" | ").Append(Cell(r.Reason)).Append(" |\n");
        }

        foreach (var problem in doc.Problems)
        {
            sb.Append("\n**Error:** ").Append(problem.ReplaceLineEndings(" ")).Append('\n');
        }

        foreach (var note in doc.Notes)
        {
            sb.Append("\nNote: ").Append(note.ReplaceLineEndings(" ")).Append('\n');
        }

        foreach (var r in doc.Results)
        {
            sb.Append("\n## ").Append(r.Rule).Append(" · ").Append(StatusLabel(r.Status)).Append("\n\n");
            if (r.Subject is { } s)
            {
                sb.Append("- Method: `").Append(s.Signature).Append("`\n");
                sb.Append("- Assembly: `").Append(s.AssemblyName).Append("`, SHA-256 `").Append(s.AssemblySha256).Append("`, ").Append(s.TargetFramework).Append('/').Append(s.Configuration)
                  .Append(r.OptimisedForm ? ", the optimised form of the build and not the DLL in its output directory" : "").Append('\n');
            }

            if (r.Theorem is not null)
            {
                sb.Append("- Theorem: `").Append(r.Theorem).Append("`\n");
            }

            if (r.Axioms is { Count: > 0 })
            {
                sb.Append("- Axioms: ").Append(string.Join(", ", r.Axioms.Select(a => "`" + a + "`"))).Append('\n');
            }

            if (r.NeedsA14 is { } needed)
            {
                sb.Append(needed ? "- Other threads: the rule holds only if none of them changes during the call what the method reads (assumption A14).\n"
                    : "- Other threads: assumption A14 is not needed. The rule holds for the values that the method read, whatever other threads write during the call.\n");
            }

            if (r.Counterexample is { } c)
            {
                sb.Append("- Counterexample: input `(").Append(string.Join(", ", c.Args)).Append(")`, ").Append(Counterexample.Subject(r.OptimisedForm)).Append(' ').Append(Counterexample.Does(c.Actual).Replace(c.Actual.Split(' ')[^1], "`" + c.Actual.Split(' ')[^1] + "`"));
                sb.Append(c.Expected is null ? "" : ", expected `" + c.Expected + "`").Append(" (source: ").Append(c.Source).Append(")\n");
            }

            if (r.Tool is { } t)
            {
                sb.Append("- Tools: `").Append(t.LeanToolchain).Append("`, Selvage ").Append(t.SelvageVersion).Append('\n');
            }

            if (r.Evidence is not null)
            {
                sb.Append("- Evidence artifact: `").Append(r.Evidence).Append("`\n");
            }

            var next = NextStep(r);
            if (next.Length > 0)
            {
                sb.Append("- Next step: ").Append(next).Append('\n');
            }
        }

        return sb.ToString();
    }

    /// <summary>SARIF 2.1.0 for code scanning user interfaces. Rules that are not proven and errors outside a rule produce results.</summary>
    public static string Sarif(ResultDocument doc, string toolVersion)
    {
        var results = new JsonArray();
        var rules = new JsonArray();
        foreach (var code in doc.Results.Where(r => r.Status != ResultStatus.Proven).Select(r => r.Code).Concat(doc.Problems.Select(CodeOf)).Distinct().Order(StringComparer.Ordinal))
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

        foreach (var problem in doc.Problems)
        {
            results.Add(new JsonObject { ["ruleId"] = CodeOf(problem), ["level"] = "error", ["message"] = new JsonObject { ["text"] = problem } });
        }

        var root = new JsonObject
        {
            ["$schema"] = "https://json.schemastore.org/sarif-2.1.0.json",
            ["version"] = "2.1.0",
            ["runs"] = new JsonArray(new JsonObject
            {
                ["tool"] = new JsonObject { ["driver"] = new JsonObject { ["name"] = "Selvage", ["version"] = toolVersion, ["rules"] = rules } },
                ["results"] = results,
            }),
        };
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true, NewLine = "\n" }) + "\n";
    }

    /// <summary>The code at the start of a problem.</summary>
    private static string CodeOf(string problem) => problem[..Math.Max(problem.IndexOf(':'), 0)];

    /// <summary>At least two spaces after the longest value.</summary>
    private static int ColumnWidth(IEnumerable<string> values, int minimum) => values.Select(v => v.Length + 2).Append(minimum).Max();

    private static string Cell(string text) => text.Replace("|", "\\|").Replace("\n", " ");
}
