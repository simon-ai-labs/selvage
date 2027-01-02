namespace Selvage.Frontend.Emit
{
    /// <summary>
    /// Translates a type-checked rule into Lean data (LS-17) and generates the hull theorem (LS-20).
    /// The output is a pure function of the rule: fully qualified names, fixed indentation,
    /// no timestamps. A domain name never ends up in Lean source text; rule IDs are restricted by
    /// <see cref="SelvageRuleId"/> to uppercase letters and digits.
    /// </summary>
    public static class LeanEmitter
    {
        public const string GeneratedNamespace = "SelvageGenerated";

        [Verify]
        public static string HullTheorem(string ruleId)
        {
            Spec.Ensures((string r) => r == "SelvageGenerated." + ruleId + ".required");

            return GeneratedNamespace + "." + ruleId + ".required";
        }

        /// <summary>A value of a type as the contract data hold it.</summary>
        public static string Value(IrType type, string text) => Value(IrExpr.Const(type, text));

        /// <summary>The definition <c>contract</c> without an enclosing namespace.</summary>
        public static string Contract(IrRule rule)
        {
            var sb = new StringBuilder();
            sb.Append("def contract : Selvage.Contract where\n");
            sb.Append("  params := [");
            for (var i = 0; i < rule.Target.Parameters.Count; i++)
            {
                sb.Append(i == 0 ? "" : ", ").Append(Ty(rule.Target.Parameters[i]));
            }

            sb.Append("]\n");
            sb.Append("  returns := ").Append(Ty(rule.Target.Returns)).Append('\n');
            sb.Append("  requires :=\n");
            Expr(sb, rule.Requires ?? IrExpr.Bool(true), 2);
            sb.Append('\n');
            sb.Append("  ensures :=\n");
            Expr(sb, rule.Ensures, 2);
            sb.Append('\n');
            return sb.ToString();
        }

        /// <summary>
        /// Hull theorem with an automatically generated proof. The required type is built from the
        /// contract data and the bytes of the method (<paramref name="extracted"/>, the section
        /// <c>Extracted</c> written by the backend); the proof is supplied by <see cref="AutoProof"/>.
        /// After the namespace come the commands whose output is the report: the type of the theorem,
        /// the origin of the bytes and the axioms it rests on. Lean checks everything. <paramref name="satisfiable"/> proves that the
        /// precondition can be met; without it the file does not say so, and the rule is not released (SEL1003).
        /// </summary>
        public static string AutoHull(IrRule rule, string extracted, string proof, string preamble = "", string? satisfiable = null)
        {
            return Hull(rule, "import Selvage.Cil\nimport Selvage.Binding\nimport Selvage.Tactics\n\n", extracted, Contract(rule) + "\n" + preamble,
                "  refine ⟨Extracted.method, Extracted.decoded, by decide +kernel, ?_⟩\n" + proof + "\n", satisfiable, "contract.Satisfiable");
        }

        /// <summary>Whether the statement is the one about exceptions (<c>Selvage.Program.Contract.Throwing</c>).</summary>
        public static bool Asks(IrRule rule) => rule.Throws.Count > 0;

        /// <summary>
        /// The start of the theorem of the rule. Lean stops a declaration after 200000 steps unless told otherwise; a method with a hundred paths needs
        /// more. The time budget and the memory limit of the run still end a proof that finds no end.
        /// </summary>
        private const string Required = "set_option maxHeartbeats 1000000 in\ntheorem required ";

        /// <summary>The theorems that can stand behind it.</summary>
        private static readonly string[] AfterTheRule = ["satisfiable", "independent"];

        /// <summary>The proof file up to the theorem of the rule: the bytes of the method and the contract.</summary>
        public static string BeforeTheorem(string hull) => hull.Substring(0, hull.IndexOf(Required, StringComparison.Ordinal));

        /// <summary>
        /// What the proof has to show, without the proof (ADR-56): contract, bytes and statements of the proof file, and <c>sorry</c> in place of each proof. It is compiled against the library of
        /// this version and compared with what was proven. It is no proof, and nothing takes it for one.
        /// </summary>
        public static string Challenge(string hull)
        {
            var required = hull.IndexOf(Required, StringComparison.Ordinal);
            var sb = new StringBuilder(hull, 0, required, hull.Length);
            foreach (var name in new[] { "theorem required ", "theorem satisfiable ", "theorem independent " })
            {
                var start = hull.IndexOf(name, required, StringComparison.Ordinal);
                if (start >= 0)
                {
                    sb.Append(hull, start, hull.IndexOf(" :=", start, StringComparison.Ordinal) - start).Append(" := sorry\n");
                }
            }

            var end = hull.IndexOf("\nend " + GeneratedNamespace, required, StringComparison.Ordinal) + 1;
            return sb.Append(hull, end, hull.IndexOf('\n', end) + 1 - end).ToString();
        }

        /// <summary>The proof file of a program as a question to a SAT solver: which input violates the rule?</summary>
        public static string Question(string hull)
            => hull.Replace("import Selvage.Program\n", "import Selvage.Program\nimport Selvage.Program.Oracle\n").Replace("  sel_program ", "  sel_oracle ");

        /// <summary>
        /// One file with a question per proof file, each a theorem in a namespace of its own (<see cref="Part"/>). All of them share the bytes of the method and its tables, unless a part
        /// has other tables: they hold the fields that its clauses name. Contract, statement and tactic are those of the proof files.
        /// </summary>
        /// <param name="ruleId">The rule all the proof files belong to.</param>
        /// <param name="hulls">Proof files of <see cref="AutoHull"/> or <see cref="ProgramHull"/>.</param>
        /// <param name="asking">The commands that have Lean report on a theorem with a statement.</param>
        public static string Parts(string ruleId, IReadOnlyList<string> hulls, Func<string, string, string> asking)
        {
            var parts = hulls.Select(h => new PartText(h)).ToList();
            var space = GeneratedNamespace + "." + ruleId;
            var shared = parts[0].Extracted;
            var sb = new StringBuilder("-- Generated by Selvage. Do not edit and do not check in.\n");
            foreach (var import in parts.SelectMany(p => p.Imports).Distinct(StringComparer.Ordinal))
            {
                sb.Append(import).Append('\n');
            }

            sb.Append("\nopen Selvage\n\nnamespace ").Append(space).Append("\n\n").Append(shared);
            for (var i = 0; i < parts.Count; i++)
            {
                var name = PartName(i);
                sb.Append("\nnamespace ").Append(name).Append("\n\n").Append(parts[i].Extracted == shared ? "" : parts[i].Extracted + "\n").Append(parts[i].Theorem).Append("end ").Append(name).Append('\n');
            }

            sb.Append("\nend ").Append(space).Append("\n\n");
            for (var i = 0; i < parts.Count; i++)
            {
                var own = space + "." + PartName(i);
                sb.Append(asking(Part(ruleId, i), own + ".contract." + (parts[i].Throws ? "Throwing" : "Obligation") + (parts[i].Calls ? "WithCalls " : " ") + (parts[i].Throws ? own + ".asked " : "") + (parts[i].Calls ? own + ".calls " : "") + (parts[i].Extracted == shared ? space : own) + ".Extracted.body"));
            }

            return sb.ToString();
        }

        /// <summary>The theorem of a question in <see cref="Parts"/>, counted from 0.</summary>
        public static string Part(string ruleId, int index) => GeneratedNamespace + "." + ruleId + "." + PartName(index) + ".required";

        private static string PartName(int index) => "part" + (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>The pieces of a proof file that a question about it needs.</summary>
        private sealed class PartText
        {
            public PartText(string hull)
            {
                Imports = hull.Split('\n').Where(l => l.StartsWith("import ", StringComparison.Ordinal)).ToList();
                const string end = "\nend Extracted\n";
                // The name of a type or method stands only behind a comment or in quotation marks, never alone in a line.
                var start = hull.IndexOf("namespace Extracted\n", StringComparison.Ordinal);
                var after = hull.IndexOf(end, StringComparison.Ordinal) + end.Length;
                Extracted = hull.Substring(start, after - start);
                var theorem = hull.IndexOf(Required, StringComparison.Ordinal);
                var stop = AfterTheRule.Select(n => hull.IndexOf("\ntheorem " + n + " ", theorem, StringComparison.Ordinal)).Where(i => i >= 0).DefaultIfEmpty(-1).Min();
                Theorem = hull.Substring(after, (stop < 0 ? hull.IndexOf("\nend " + GeneratedNamespace, theorem, StringComparison.Ordinal) : stop) + 1 - after).TrimStart('\n');
                Throws = hull.Contains(Required + ": contract.Throwing", StringComparison.Ordinal);
                Calls = hull.IndexOf("WithCalls ", theorem, StringComparison.Ordinal) >= 0;
            }

            public IReadOnlyList<string> Imports { get; }
            public string Extracted { get; }

            /// <summary>The contract and the theorem.</summary>
            public string Theorem { get; }
            public bool Throws { get; }
            public bool Calls { get; }
        }

        private static string Hull(IrRule rule, string imports, string extracted, string contract, string proof, string? satisfiable, string statement, bool calls = false, IReadOnlyList<int>? independent = null, PortablePart? portable = null, bool carried = false)
        {
            if (!SelvageRuleId.IsValid(rule.Id))
            {
                throw new ArgumentException("Invalid rule ID.", nameof(rule));
            }

            var space = GeneratedNamespace + "." + rule.Id;
            var sb = new StringBuilder();
            sb.Append("-- Generated by Selvage. Do not edit and do not check in.\n");
            sb.Append(imports);
            sb.Append("open Selvage\n\n");
            sb.Append("namespace ").Append(space).Append("\n\n");
            sb.Append("/-- SHA-256 of this file with an empty text here. Lean prints it, so that its report belongs to this file and no other. -/\n");
            var digest = sb.Append(DigestStart).Length;
            sb.Append("\"\n\n");
            // The statement, as seen from a namespace.
            string Statement(string from) => from + (Asks(rule) ? "contract.Throwing" : "contract.Obligation") + (calls ? "WithCalls " : " ")
                + (Asks(rule) ? from + "asked " : "") + (calls ? from + "calls " : "") + from + "Extracted.body";
            if (portable is not null)
            {
                sb.Append("namespace ").Append(PortableName).Append("\n\n").Append(PortableText(portable, carried ? "" : proof, Statement(""))).Append("end ").Append(PortableName).Append("\n\n");
            }

            sb.Append(extracted).Append('\n');
            sb.Append(contract);
            var name = carried ? CarriedName : "required";
            string Shown(string from) => (carried ? Statement(from + PortableName + ".") + " → " : "") + Statement(from);
            sb.Append(carried ? Required.Replace(" required ", " " + CarriedName + " ") : Required).Append(": ").Append(Shown(""));
            if (portable is null)
            {
                sb.Append(" := by\n").Append(proof);
            }
            else
            {
                sb.Append(" :=\n  ").Append(carried ? "" : "(").Append("Selvage.Program.Contract.").Append(Asks(rule) ? "Throwing" : "Obligation").Append(calls ? "WithCalls" : "").Append(".bind (r := .of [")
                    .Append(string.Join(", ", portable.Exchanges.Select(e => "(0x" + e.From.ToString("X8", System.Globalization.CultureInfo.InvariantCulture) + ", 0x" + e.To.ToString("X8", System.Globalization.CultureInfo.InvariantCulture) + ")")))
                    .Append("] ").Append(PortableName).Append(".Extracted.body (by decide +kernel)) rfl ").Append(calls ? "rfl " : "").Append("(by decide +kernel)").Append(carried ? "" : ") " + PortableName + ".required").Append('\n');
            }

            if (satisfiable is not null)
            {
                sb.Append("theorem satisfiable : ").Append(statement).Append(" :=\n  ").Append(satisfiable).Append('\n');
            }

            const string Threads = "Selvage.Program.Independent ";
            if (independent is not null)
            {
                sb.Append("theorem independent : ").Append(Threads).Append("Extracted.body :=\n  .of_check [").Append(string.Join(", ", independent.Select(t => "0x" + t.ToString("X8", System.Globalization.CultureInfo.InvariantCulture)))).Append("] (by decide +kernel)\n");
            }

            sb.Append("end ").Append(space).Append("\n\n");
            sb.Append("#check (").Append(space).Append('.').Append(name).Append(" : ").Append(Shown(space + ".")).Append(")\n");
            sb.Append("#print ").Append(space).Append(".proofSha256\n");
            sb.Append("#print axioms ").Append(space).Append('.').Append(name).Append('\n');
            if (satisfiable is not null)
            {
                sb.Append("#check (").Append(space).Append(".satisfiable : ").Append(space).Append('.').Append(statement.Replace(" Extracted", " " + space + ".Extracted")).Append(")\n");
                sb.Append("#print axioms ").Append(space).Append(".satisfiable\n");
            }

            if (independent is not null)
            {
                sb.Append("#check (").Append(space).Append(".independent : ").Append(Threads).Append(space).Append(".Extracted.body)\n");
                sb.Append("#print axioms ").Append(space).Append(".independent\n");
            }

            return sb.Insert(digest, Sha256(sb.ToString())).ToString();
        }

        private static string Sha256(string text) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));

        /// <summary>The namespace of the program without the tokens of its DLL (ADR-68).</summary>
        private const string PortableName = "Portable";

        private const string CarriedName = "carried";

        /// <summary>The theorem of <see cref="ProgramHull"/> with <c>carried</c>.</summary>
        [Verify]
        public static string CarriedTheorem(string ruleId)
        {
            Spec.Ensures((string r) => r == "SelvageGenerated." + ruleId + ".carried");

            return GeneratedNamespace + "." + ruleId + "." + CarriedName;
        }

        /// <param name="proof">Empty: only the definitions that the statement names.</param>
        [Verify]
        private static string PortableText(PortablePart portable, string proof, string statement)
        {
            Spec.Requires(portable != null && proof != null);
            Spec.Ensures((string r) => r == portable.Extracted + "\n" + portable.Contract + "\n" + (proof.Length == 0 ? "" : "set_option maxHeartbeats 1000000 in\ntheorem required : " + statement + " := by\n" + proof));

            return portable.Extracted + "\n" + portable.Contract + "\n" + (proof.Length == 0 ? "" : Required + ": " + statement + " := by\n" + proof);
        }

        /// <summary>The digest of the part of a proof file that is about the program without tokens: everything between the start and the end of its namespace, and the libraries it is checked with.</summary>
        public static string PortableDigest(string hull)
        {
            const string end = "\nend " + PortableName + "\n";
            var start = hull.IndexOf("namespace " + PortableName + "\n", StringComparison.Ordinal);
            var imports = string.Concat(hull.Split('\n').Where(l => l.StartsWith("import ", StringComparison.Ordinal)).Select(l => l + "\n"));
            return Sha256(string.Concat(imports, hull.AsSpan(start, hull.IndexOf(end, start, StringComparison.Ordinal) + end.Length - start)));
        }

        private const string DigestStart = "def proofSha256 : String := \"";

        /// <summary>The digest a proof file carries and Lean prints. It covers everything else in the file, and nothing in the file names the DLL (ADR-19).</summary>
        public static string ProofDigest(string hull) => hull.Substring(hull.IndexOf(DigestStart, System.StringComparison.Ordinal) + DigestStart.Length, 64);

        /// <summary>
        /// The definition <c>contract</c> for the model of programs. A place is a path of field tokens; what they are in this
        /// assembly comes from <paramref name="classToken"/> and <paramref name="fieldToken"/>.
        /// With <paramref name="inputs"/> it also says what C# guarantees about its input: a <c>decimal</c> is a number that rounding leaves alone (ADR-48). A
        /// rule about a called method goes without it, since the caller has to show only what the user wrote.
        /// </summary>
        public static string ProgramContract(IrRule rule, Func<string, string> classToken, Func<IrField, string> fieldToken, IReadOnlyList<(IrLoop Loop, int Head, IReadOnlyList<int> Slots)>? loops = null, bool inputs = true)
        {
            string Kind(IrSlot slot) => slot.Element is { } element ? (slot.IsList ? ".list (" + Kind(element) : ".array (" + (element.Number is { } entry ? Number(IrArray.Stored(entry), IrArray.Stored(entry).Type()) : Kind(element))) + ")" : slot.Scalar is { } scalar ? Number(slot.Number, scalar) : slot.IsKeyed ? ".ref none" : ".ref (some " + classToken(slot.Name) + ")";
            string Number(IrNumber? number, IrType scalar)
                => scalar == IrType.BigInteger ? ".big" : scalar == IrType.Decimal ? ".dec" : number is { } n && n != IrNumber.Int32 && n != IrNumber.Int64
                    ? ".num ." + (n.IsSigned() ? "i" : "u") + n.Bits().ToString(System.Globalization.CultureInfo.InvariantCulture)
                    : "." + scalar.ToString().ToLowerInvariant();
            // At a loop the arguments of the call are followed by the parameters and the local variables as they are there.
            var slots = (IReadOnlyList<int>)[];
            int Root(int root) => root >= IrLoop.Local ? 2 * rule.Target.Arguments.Count + slots[root - IrLoop.Local] : IrTyping.Position(root, rule.Target.Arguments.Count);
            // In a condition for entries the two entries come first (IrObservation.CallRoot).
            var entries = 0;
            int Shifted(int root) => root < entries ? root : entries + Root(root - entries);
            string Place(IrPlace p) => "⟨" + (p.Root == IrPlace.ResultRoot ? ".result" : ".arg " + Shifted(p.Root).ToString(System.Globalization.CultureInfo.InvariantCulture))
                + ", [" + string.Join(", ", p.Fields.Select(fieldToken)) + "], " + (p.Old ? "true" : "false") + "⟩";
            // Null has the length of the empty text, and nothing asks for its number.
            string Joined(IrJoined t) => t.Left != null ? "(.join " + Joined(t.Left) + " " + Joined(t.Right!) + ")"
                : t.Place != null ? (t.IsNumber ? "(.decimal " : "(.place ") + Place(t.Place) + ")"
                : "(.literal " + (t.Text is null ? BigInteger.Zero : IrText.Number(t.Text)).ToString(System.Globalization.CultureInfo.InvariantCulture) + " " + (t.Text ?? "").Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + ")";
            string Observation(IrObservation o)
            {
                switch (o.Kind)
                {
                    case IrObservationKind.Value: return ".value " + Place(o.Place) + " " + Read(o.Type);
                    case IrObservationKind.IsNull: return ".isNull " + Place(o.Place);
                    case IrObservationKind.Entry:
                        return ".entry " + Place(o.Place) + " " + Place(o.Other!) + " [" + string.Join(", ", o.Below.Select(fieldToken)) + "] " + (o.AsksForNull ? "none" : "(some " + Read(o.Type) + ")");
                    case IrObservationKind.Joined: return ".joined " + Joined(o.Text!) + (o.Type == IrType.Int32 ? " true" : " false");
                    case IrObservationKind.Asked:
                        return ".asked " + Place(o.Place) + (o.Key!.Place is { } key ? " (.place " + Place(key)
                            : " (.literal (" + o.Key.Constant!.Value + ")") + ") " + Read(o.Type);
                    default: return ".same " + Place(o.Place) + " " + Place(o.Other!);
                }
            }

            // In Lean the comparisons of arrays and lists follow the other observations.
            static (List<IrObservation> Single, List<IrObservation> Arrays, List<int> Position) Ordered(IReadOnlyList<IrObservation> read)
            {
                var order = read.OrderBy(o => o.Kind == IrObservationKind.Items).ToList();
                return (order.Where(o => o.Kind != IrObservationKind.Items).ToList(), order.Where(o => o.Kind == IrObservationKind.Items).ToList(), read.Select(o => order.IndexOf(o)).ToList());
            }

            var observed = rule.Observed;
            var (single, arrays, position) = Ordered(observed);
            string Items(IrObservation o)
            {
                var text = new StringBuilder("⟨" + Place(o.Place) + ", " + Place(o.Other!) + ",\n    [");
                entries = IrObservation.CallRoot;
                text.Append(string.Join(",\n      ", o.Entries.Select(Observation))).Append("],\n");
                entries = 0;
                Expr(text, o.Equal!, 2);
                return text.Append(o.AnyOrder ? ",\n    true, " : ",\n    false, ").Append(o.UpTo is { } upTo ? "some (" + Observation(IrObservation.Value(upTo, IrType.Int32)) + ")" : "none").Append(o.IsCount ? ", true⟩" : ", false⟩").ToString();
            }

            var sb = new StringBuilder();
            sb.Append("def contract : Selvage.Program.Contract where\n");
            sb.Append("  params := [").Append(string.Join(", ", rule.Target.Arguments.Select(Kind))).Append("]\n");
            sb.Append("  returns := ").Append(rule.Target.Result.IsVoid ? "none" : "some (" + Kind(rule.Target.Result) + ")").Append('\n');
            sb.Append("  observe := [").Append(string.Join(",\n    ", single.Select(Observation))).Append("]\n");
            if (arrays.Count > 0)
            {
                sb.Append("  items := [").Append(string.Join(",\n    ", arrays.Select(Items))).Append("]\n");
            }

            // Only what can be read for every input: behind another object the condition would take those with null out of the rule.
            var decimals = !inputs ? new List<int>() : Enumerable.Range(0, observed.Count).Where(i => observed[i] is { Kind: IrObservationKind.Value, Type: IrType.Decimal, Place: var at } && at.Root != IrPlace.ResultRoot
                && (at.Fields.Count == 0 || (at.Fields.Count == 1 && at.Root == 0 && rule.Target.IsInstance))).ToList();
            sb.Append("  requires :=\n");
            sb.Append(string.Concat(decimals.Select(_ => "    (Selvage.Expr.binary Selvage.Op2.and false\n")));
            Expr(sb, rule.Requires ?? IrExpr.Bool(true), 2, position);
            foreach (var i in decimals)
            {
                var number = "(Selvage.Expr.param " + position[i].ToString(System.Globalization.CultureInfo.InvariantCulture) + " " + Read(IrType.Decimal) + ")";
                sb.Append("\n    (Selvage.Expr.binary Selvage.Op2.eq false (Selvage.Expr.unary Selvage.Op1.round false ").Append(number).Append(") ").Append(number).Append("))");
            }

            sb.Append("\n  ensures :=\n");
            Expr(sb, rule.Ensures, 2, position);
            sb.Append('\n');
            if (Asks(rule))
            {
                sb.Append("\n/-- The exceptions the rule asks for, and when. -/\ndef asked : Selvage.Program.Asked := [");
                for (var i = 0; i < rule.Throws.Count; i++)
                {
                    sb.Append(i == 0 ? "\n" : ",\n").Append("  (.").Append(ExceptionName(rule.Throws[i].Exception)).Append(",\n");
                    Expr(sb, rule.Throws[i].Condition, 2, position);
                    sb.Append(')');
                }

                sb.Append("]\n");
            }

            if (loops is { Count: > 0 })
            {
                sb.Append("\n/-- What the source text says about the loops. It helps the proof and changes nothing about the statement. -/\ndef loops : List Selvage.Program.Invariant := [");
                for (var i = 0; i < loops.Count; i++)
                {
                    slots = loops[i].Slots;
                    var (values, conditions, places) = Ordered(loops[i].Loop.Observations);
                    sb.Append(i == 0 ? "\n" : ",\n").Append("  ⟨").Append(loops[i].Head.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append(", [")
                        .Append(string.Join(",\n    ", values.Select(Observation))).Append("],\n");
                    Expr(sb, loops[i].Loop.Invariant, 2, places);
                    sb.Append(",\n");
                    Expr(sb, loops[i].Loop.Measure, 2, places);
                    sb.Append(",\n    [").Append(string.Join(",\n    ", conditions.Select(Items))).Append("]⟩");
                }

                sb.Append("]\n");
            }

            return sb.ToString();
        }

        /// <summary>
        /// Hull theorem about a program (ADR-05). Floating-point parameters use the IEEE comparison tactic. Other proofs run over all paths or with <paramref name="cases"/>
        /// over all inputs. A rule that names exceptions, one about a program with a <c>catch</c> and one with clauses at its <paramref name="loops"/> have a tactic of their own. <paramref name="fuel"/> bounds the instructions of a path or run. The commands at the end are those of <see cref="AutoHull"/>.
        /// With <paramref name="independent"/>, the methods of the program with each before the ones it calls, the file also proves that the rule holds although other threads write (ADR-47).
        /// With <paramref name="portable"/> the proof is about the program without the tokens of the DLL, and a second theorem carries it over to the bytes of the DLL (ADR-68). With <paramref name="carried"/>
        /// the file has only this second one: if the rule holds for the program without tokens, it holds for the bytes.
        /// </summary>
        public static string ProgramHull(IrRule rule, string extracted, string contract, int fuel, string? satisfiable = null, bool cases = false, bool loops = false, bool catches = false, bool calls = false, IReadOnlyList<int>? independent = null, PortablePart? portable = null, bool carried = false)
        {
            // Only this tactic knows the entries before a position (ADR-12), and one at a position beside a condition for all (ADR-79).
            var outcomes = Asks(rule) || loops || catches || rule.Observed.Any(o => o.UpTo != null) || (rule.Observed.Any(o => o.Kind == IrObservationKind.Entry) && rule.Observed.Any(o => o.Kind == IrObservationKind.Items));
            var limit = fuel.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string Complete(string imports, string proof)
            {
                if (calls)
                {
                    imports += cases ? "import Selvage.Program.Calls\n" : "import Selvage.Program.CallPaths\n";
                    var checkCalls = (cases ? "sel_call_cases " : "sel_call_paths ") + limit + (outcomes ? " throws" : "");
                    proof = "  constructor\n  · " + proof.TrimStart() + "  · " + checkCalls + "\n";
                }

                imports += portable is null ? "" : "import Selvage.Program.Renaming\n";
                imports += independent is null ? "" : "import Selvage.Program.Threads\n";
                return Hull(rule, imports + "\n", extracted, contract + "\n", proof, satisfiable, "contract.Satisfiable Extracted.body", calls, independent, portable, carried);
            }

            if (!outcomes && !cases && rule.Target.IsScalar && rule.Target.Parameters.Count > 0 &&
                rule.Target.Parameters.All(t => t is IrType.Single or IrType.Double))
            {
                return Complete("import Selvage.Program\nimport Selvage.Program.Floats\n", "  sel_float_program contract\n");
            }

            return Complete("import Selvage.Program\n",
                (outcomes ? "  sel_outcomes " : cases ? "  sel_cases " : "  sel_program ") + limit + (loops ? " loops" : outcomes ? " []" : "") + "\n");
        }

        /// <summary>The name in <c>Selvage.Program.Exn</c>.</summary>
        private static string ExceptionName(string exception)
        {
            var name = exception.Substring("System.".Length, exception.Length - "System.".Length - "Exception".Length);
            return char.ToLowerInvariant(name[0]) + name.Substring(1);
        }

        /// <summary>The name of the type in <c>Selvage.Ty</c> (<c>proofs/Selvage/Expr.lean</c>).</summary>
        [Verify]
        internal static string Ty(IrType type)
        {
            Spec.Throws<ArgumentOutOfRangeException>(type < IrType.Bool || type > IrType.UInt64);
            Spec.Ensures((string r) => r == (type == IrType.Bool ? "Selvage.Ty.bool" : type == IrType.Int32 ? "Selvage.Ty.int32" : type == IrType.Int64 ? "Selvage.Ty.int64"
                : type == IrType.UInt32 ? "Selvage.Ty.uint32" : "Selvage.Ty.uint64"));

            switch (type)
            {
                case IrType.Bool: return "Selvage.Ty.bool";
                case IrType.Int32: return "Selvage.Ty.int32";
                case IrType.Int64: return "Selvage.Ty.int64";
                case IrType.UInt32: return "Selvage.Ty.uint32";
                case IrType.UInt64: return "Selvage.Ty.uint64";
                default: throw new ArgumentOutOfRangeException(nameof(type));
            }
        }

        /// <summary>Program contracts can read additional scalar types outside the single-method profile.</summary>
        private static string Read(IrType type) => type switch
        {
            IrType.BigInteger or IrType.Decimal => "Selvage.Ty.big",
            IrType.Single => "Selvage.Ty.single",
            IrType.Double => "Selvage.Ty.double",
            _ => Ty(type),
        };

        /// <param name="position">Where an input stands in Lean, if not at its own index.</param>
        private static void Expr(StringBuilder sb, IrExpr e, int depth, IReadOnlyList<int>? position = null)
        {
            sb.Append(' ', depth * 2);
            switch (e.Kind)
            {
                case IrKind.Const:
                    sb.Append("(Selvage.Expr.const ").Append(Value(e)).Append(')');
                    return;
                case IrKind.Param:
                    sb.Append("(Selvage.Expr.param ").Append((position?[e.Index] ?? e.Index).ToString(System.Globalization.CultureInfo.InvariantCulture)).Append(' ').Append(Read(e.Type)).Append(')');
                    return;
                case IrKind.Result:
                    sb.Append("(Selvage.Expr.result ").Append(Read(e.Type)).Append(')');
                    return;
                case IrKind.Unary:
                    sb.Append("(Selvage.Expr.unary Selvage.Op1.").Append(e.Op == IrOp.IsNaN ? "isNaN" : IrJsonWriter.OpName(e.Op)).Append(e.Checked ? " true" : " false").Append('\n');
                    break;
                // A sum of decimals is the exact one, rounded (ADR-48).
                case IrKind.Binary when e.Type == IrType.Decimal:
                    sb.Append("(Selvage.Expr.unary Selvage.Op1.round false\n").Append(' ', depth * 2).Append(" (Selvage.Expr.binary Selvage.Op2.").Append(BinaryName(e.Op)).Append(" false\n");
                    break;
                case IrKind.Binary:
                    sb.Append("(Selvage.Expr.binary Selvage.Op2.").Append(BinaryName(e.Op)).Append(e.Checked ? " true" : " false").Append('\n');
                    break;
                case IrKind.Cond:
                    sb.Append("(Selvage.Expr.cond\n");
                    break;
                case IrKind.Widen:
                    sb.Append("(Selvage.Expr.widen\n");
                    break;
                case IrKind.WidenUn:
                    sb.Append("(Selvage.Expr.widenUn\n");
                    break;
                case IrKind.WidenBig:
                    sb.Append("(Selvage.Expr.widenBig\n");
                    break;
                case IrKind.WidenDec:
                    sb.Append("(Selvage.Expr.binary Selvage.Op2.mul false (Selvage.Expr.const (Selvage.Val.big ").Append(IrDecimal.One.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append(")) (Selvage.Expr.widenBig\n");
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(e));
            }

            for (var i = 0; i < e.Children.Count; i++)
            {
                Expr(sb, e.Children[i], depth + 1, position);
                sb.Append(i == e.Children.Count - 1 ? ")" : "\n");
            }

            if (e.Kind == IrKind.WidenDec || (e.Kind == IrKind.Binary && e.Type == IrType.Decimal))
            {
                sb.Append(')');
            }
        }

        private static string BinaryName(IrOp op)
            => op == IrOp.BitAnd ? "bitAnd" : op == IrOp.BitOr ? "bitOr" : op == IrOp.BitXor ? "bitXor" : IrJsonWriter.OpName(op);

        private static string Value(IrExpr e)
        {
            if (e.Type == IrType.Bool)
            {
                return e.Value == "true" ? "(Selvage.Val.bool true)" : "(Selvage.Val.bool false)";
            }

            if (!IrConstants.IsValid(e.Type, e.Value))
            {
                throw new ArgumentException("Constant outside the value range: " + e.Value);
            }

            var number = BigInteger.Parse(e.Value!, System.Globalization.CultureInfo.InvariantCulture);
            // Literals in the width of the type: non-negative ones directly, negative ones as a negation.
            var ctor = e.Type is IrType.BigInteger or IrType.Decimal ? "big" : e.Type.ToString().ToLowerInvariant();
            var literal = number.Sign < 0
                ? "(-" + BigInteger.Negate(number).ToString(System.Globalization.CultureInfo.InvariantCulture) + ")"
                : number.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return "(Selvage.Val." + ctor + " " + literal + ")";
        }
    }

    /// <summary>The program of a proof file without the tokens of its DLL (ADR-68).</summary>
    public sealed class PortablePart
    {
        public PortablePart(string extracted, string contract, IReadOnlyList<(int From, int To)> exchanges)
        {
            Extracted = extracted;
            Contract = contract;
            Exchanges = exchanges;
        }

        /// <summary>The section <c>Extracted</c>.</summary>
        public string Extracted { get; }

        /// <summary>The contract with the same numbers.</summary>
        public string Contract { get; }

        /// <summary>The exchanges of numbers, one after the other, that turn the program of the DLL into this one.</summary>
        public IReadOnlyList<(int From, int To)> Exchanges { get; }
    }
}
