namespace Selvage.Reporting;

/// <summary>What a report says about a code in general: the page about it, one sentence, and the whole meaning.</summary>
public sealed record RuleHelp(string Link, string Summary, string Meaning);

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

    private const string TakeOut = "Take what the message names out of the method and pass its result in.";
    private const string Smaller = "Split the method or the rule: fewer branches and fewer clauses in one method.";

    /// <summary>The one change that makes a rule say less. It never comes first (issue 214).</summary>
    private const string LastResort = " Add a condition to Spec.Requires only if the callers guarantee it; the rule then says nothing about the other inputs.";

    private const string OfALoop = "Say in Spec.Invariant what is true each time the loop decides whether to go on, and name in Spec.Decreases a number that falls. Both only help the proof; they do not change the rule.";
    private const string OfTheReturn = "Follow the path named: can the code overflow or throw there? If so, correct the code, or name an intended exception in Spec.Throws." + LastResort;
    private const string OfAClause = "Check this clause for the path named by hand. If it is wrong, correct the code or the clause. If it holds, take the calculation out of the method and prove the decision that remains. "
        + "Products, quotients and remainders of two values that are not constant are covered only in part." + LastResort;
    private const string OfTheTime = Smaller + " A larger SelvageTimeoutSeconds helps only if the proof was nearly finished.";

    [Verify]
    internal static string StepFor(OpenCause cause)
    {
        Spec.Ensures((string r) => (r == OfALoop) == (cause == OpenCause.Loop) && (r == OfTheReturn) == (cause == OpenCause.Return) && (r == OfAClause) == (cause == OpenCause.Clause));
        Spec.Ensures((string r) => (r == OfTheTime) == (cause == OpenCause.Budget) && (r == Smaller) == (cause == OpenCause.Size) && (r == TakeOut) == (cause == OpenCause.Uncovered));

        return cause switch
        {
            OpenCause.Loop => OfALoop,
            OpenCause.Return => OfTheReturn,
            OpenCause.Clause => OfAClause,
            OpenCause.Budget => OfTheTime,
            OpenCause.Size => Smaller,
            OpenCause.Uncovered => TakeOut,
            _ => "",
        };
    }

    /// <summary>The next step of an open rule, to be put behind its message on the same line. Empty for every other result.</summary>
    public static string Behind(RuleResult r)
        => r.Status is ResultStatus.Unknown or ResultStatus.Unsupported && NextStep(r) is { Length: > 0 } next ? " Next step: " + next : "";

    public static string NextStep(RuleResult r) => r.Status switch
    {
        ResultStatus.Proven => "",
        ResultStatus.Refuted => $"Correct the implementation or the contract; the counterexample is reproducible on {Counterexample.Subject(r.OptimisedForm)}.",
        ResultStatus.Unknown => r.Cause is { } cause ? StepFor(cause) : "",
        ResultStatus.Unsupported => TakeOut,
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

    /// <param name="where">The place that the message of the build names for a rule.</param>
    public static string Markdown(ResultDocument doc, Func<RuleResult, SourcePlace?>? where = null)
    {
        var sb = new StringBuilder();
        sb.Append("# Selvage evidence report\n\n");
        sb.Append("Profile ").Append(ForeignText.Code(doc.Profile)).Append(", catalog ").Append(ForeignText.Code(doc.CatalogVersion)).Append(". ");
        sb.Append(doc.Released ? "**Release: yes.**" : $"**Release: no** (exit code {doc.ExitCode}).").Append("\n\n");
        sb.Append("A green entry means: the named theorem is checked for the named DLL. It says nothing about methods, profiles or environments outside this line.\n\n");
        sb.Append("| Rule | Title | Status | Level | Code | Cause |\n|---|---|---|---|---|---|\n");
        foreach (var r in doc.Results)
        {
            sb.Append("| ").Append(ForeignText.Plain(r.Rule)).Append(" | ").Append(ForeignText.Plain(r.Title ?? "")).Append(" | ").Append(StatusLabel(r.Status)).Append(" | ")
              .Append(LevelLabel(r.Level)).Append(" | ").Append(r.Code).Append(" | ").Append(ForeignText.Plain(r.Reason)).Append(" |\n");
        }

        foreach (var problem in doc.Problems)
        {
            sb.Append("\n**Error:** ").Append(ForeignText.Plain(problem)).Append('\n');
        }

        foreach (var note in doc.Notes)
        {
            sb.Append("\nNote: ").Append(ForeignText.Plain(note)).Append('\n');
        }

        foreach (var r in doc.Results)
        {
            sb.Append("\n## ").Append(ForeignText.Plain(r.Rule)).Append(" · ").Append(StatusLabel(r.Status)).Append("\n\n");
            if (r.Status != ResultStatus.Proven && where?.Invoke(r) is { } at)
            {
                sb.Append("- Location: ").Append(ForeignText.Code(string.Create(CultureInfo.InvariantCulture, $"{at.File}:{at.Line}:{at.Column}"))).Append('\n');
            }

            if (r.Subject is { } s)
            {
                sb.Append("- Method: ").Append(ForeignText.Code(s.Signature)).Append('\n');
                sb.Append("- Assembly: ").Append(ForeignText.Code(s.AssemblyName)).Append(", SHA-256 ").Append(ForeignText.Code(s.AssemblySha256)).Append(", ")
                  .Append(ForeignText.Plain($"{s.TargetFramework}/{s.Configuration}"))
                  .Append(r.OptimisedForm ? ", the optimised form of the build and not the DLL in its output directory" : "").Append('\n');
            }

            if (r.Theorem is not null)
            {
                sb.Append("- Theorem: ").Append(ForeignText.Code(r.Theorem)).Append('\n');
            }

            if (r.Axioms is { Count: > 0 })
            {
                sb.Append("- Axioms: ").Append(string.Join(", ", r.Axioms.Select(ForeignText.Code))).Append('\n');
            }

            if (r.NeedsA14 is { } needed)
            {
                sb.Append(needed ? "- Other threads: the rule holds only if none of them changes during the call what the method reads (assumption A14).\n"
                    : "- Other threads: assumption A14 is not needed. The rule holds for the values that the method read, whatever other threads write during the call.\n");
            }

            foreach (var hint in r.Hints ?? [])
            {
                sb.Append("- Hint ").Append(hint.Code).Append(": ").Append(ForeignText.Plain(string.Create(CultureInfo.InvariantCulture, $"{hint.Place.File}:{hint.Place.Line}: {hint.Text}"))).Append('\n');
            }

            if (r.Counterexample is { } c)
            {
                var (verb, value) = Counterexample.Outcome(c.Actual);
                sb.Append("- Counterexample: input ").Append(ForeignText.Code($"({string.Join(", ", c.Args)})")).Append(", ").Append(Counterexample.Subject(r.OptimisedForm)).Append(' ').Append(verb).Append(' ').Append(ForeignText.Code(value));
                sb.Append(c.Expected is null ? "" : ", expected " + ForeignText.Code(c.Expected)).Append(" (source: ").Append(ForeignText.Plain(c.Source)).Append(")\n");
            }

            if (r.Tool is { } t)
            {
                sb.Append("- Tools: ").Append(ForeignText.Code(t.LeanToolchain)).Append(", Selvage ").Append(ForeignText.Plain(t.SelvageVersion)).Append('\n');
            }

            if (r.Evidence is not null)
            {
                sb.Append("- Evidence artifact: ").Append(ForeignText.Code(r.Evidence)).Append('\n');
            }

            var next = NextStep(r);
            if (next.Length > 0)
            {
                sb.Append("- Next step: ").Append(next).Append('\n');
            }
        }

        return sb.ToString();
    }

    /// <summary>The codes of everything that is not proven, each once and in order.</summary>
    public static IReadOnlyList<string> CodesOf(ResultDocument doc)
        => [.. doc.Results.Where(r => r.Status != ResultStatus.Proven).Select(r => r.Code).Concat(doc.Problems.Select(CodeOf)).Distinct().Order(StringComparer.Ordinal)];

    /// <summary>SARIF 2.1.0 for code scanning user interfaces. Rules that are not proven and errors outside a rule produce results.</summary>
    /// <param name="where">The place that the message of the build names for a rule.</param>
    public static string Sarif(ResultDocument doc, string toolVersion, Func<string, RuleHelp?>? help = null, Func<RuleResult, SourcePlace?>? where = null)
    {
        var results = new JsonArray();
        var rules = new JsonArray();
        foreach (var code in CodesOf(doc))
        {
            var rule = new JsonObject { ["id"] = code };
            if (help?.Invoke(code) is { } known)
            {
                rule["shortDescription"] = new JsonObject { ["text"] = known.Summary };
                rule["fullDescription"] = new JsonObject { ["text"] = known.Meaning };
                rule["helpUri"] = known.Link;
            }

            rules.Add(rule);
        }

        foreach (var r in doc.Results.Where(r => r.Status != ResultStatus.Proven))
        {
            var result = new JsonObject
            {
                ["ruleId"] = r.Code,
                ["level"] = r.Status is ResultStatus.Unknown or ResultStatus.Unsupported ? "warning" : "error",
                ["message"] = new JsonObject { ["text"] = $"{r.Rule}: {StatusLabel(r.Status)}. {r.Reason}{Behind(r)}" },
                ["properties"] = new JsonObject { ["rule"] = r.Rule, ["profile"] = r.Profile, ["status"] = StatusLabel(r.Status) },
            };
            if (where?.Invoke(r) is { } at)
            {
                result["locations"] = new JsonArray(new JsonObject
                {
                    ["physicalLocation"] = new JsonObject
                    {
                        ["artifactLocation"] = new JsonObject { ["uri"] = ForeignText.UriOf(at.File) },
                        ["region"] = new JsonObject { ["startLine"] = at.Line, ["startColumn"] = at.Column },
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
                ["columnKind"] = "utf16CodeUnits",
                ["results"] = results,
            }),
        };
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true, NewLine = "\n" }) + "\n";
    }

    /// <summary>The code at the start of a problem.</summary>
    private static string CodeOf(string problem) => problem[..Math.Max(problem.IndexOf(':'), 0)];

    /// <summary>At least two spaces after the longest value.</summary>
    private static int ColumnWidth(IEnumerable<string> values, int minimum) => values.Select(v => v.Length + 2).Append(minimum).Max();
}
