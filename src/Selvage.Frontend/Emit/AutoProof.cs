namespace Selvage.Frontend.Emit
{
    /// <summary>
    /// Generates the Lean proof of a rule whose inputs are few enough to go through one by one: all assignments
    /// (<c>bool</c> only) and all pairs of state and action ([Transition]). The signature decides. The proof is about the
    /// instructions extracted from the DLL, and Lean checks it.
    ///
    /// Every other method is proven as a program (ADR-05), which needs no text generated from its body.
    /// </summary>
    public static class AutoProof
    {
        /// <summary>The most truth values whose assignments are tried one by one: 32 cases. A method with more of them is proven like any other.</summary>
        private const int MaxEnumerated = 5;

        public sealed class Result
        {
            internal Result(string proof, string strategy, string preamble = "")
            {
                Proof = proof;
                Strategy = strategy;
                Preamble = preamble;
            }

            /// <summary>Auxiliary theorems placed before the theorem, one per case.</summary>
            public string Preamble { get; }

            /// <summary>Name of the strategy.</summary>
            public string Strategy { get; }

            /// <summary>The tactic block that proves <c>Selvage.Cil.Holds contract Extracted.method</c> (see <see cref="LeanEmitter.AutoHull"/>).</summary>
            public string Proof { get; }
        }

        /// <summary>The proof by cases, or null if the inputs of the method are not few enough for one.</summary>
        public static Result? For(IMethodSymbol method)
        {
            if (!method.IsStatic || method.Parameters.Any(p => p.RefKind != RefKind.None))
            {
                return null;
            }

            if (method.GetAttributes().FirstOrDefault(a => a.AttributeClass?.Name == "TransitionAttribute"
                    && a.AttributeClass.ContainingNamespace?.ToDisplayString() == "Selvage") is AttributeData transition
                && method.Parameters.Length == 2 && method.Parameters.All(p => p.Type.SpecialType == SpecialType.System_Int32)
                && method.ReturnType.SpecialType == SpecialType.System_Int32)
            {
                int Number(string key) => transition.NamedArguments.Where(a => a.Key == key).Select(a => a.Value.Value as int? ?? 0).FirstOrDefault();
                var states = Number("StateCount");
                var actions = Number("ActionCount");
                // Where the workflow starts does not matter to its transitions.
                return IrTyping.IsWorkflow(states, actions, 0) ? Transition(states, actions) : null;
            }

            return method.Parameters.Length is >= 1 and <= MaxEnumerated
                && method.ReturnType.SpecialType == SpecialType.System_Boolean
                && method.Parameters.All(p => p.Type.SpecialType == SpecialType.System_Boolean)
                ? Booleans(method.Parameters.Length)
                : null;
        }

        /// <summary>
        /// Finite strategy for truth values: every assignment of the parameters is executed individually on
        /// the extracted instructions and the postcondition is decided per case.
        /// The body of the C# method is not read for this.
        /// </summary>
        private static Result Booleans(int arity)
        {
            var names = Enumerable.Range(0, arity).Select(i => "p" + i).ToList();
            var values = string.Join(", ", names.Select(n => ".bool " + n));
            var sb = new StringBuilder();
            sb.Append("  intro args typed pre\n");
            sb.Append("  have typed' : args.map Val.ty = [").Append(string.Join(", ", Enumerable.Repeat(".bool", arity))).Append("] := typed\n");
            sb.Append("  obtain ⟨").Append(string.Join(", ", names)).Append(", rfl⟩ : ∃ ").Append(string.Join(" ", names)).Append(" : Bool, args = [").Append(values).Append("] := by\n");
            sb.Append("    match args, typed' with\n");
            sb.Append("    | [").Append(values).Append("], _ => exact ⟨").Append(string.Join(", ", names)).Append(", rfl⟩\n");
            sb.Append("  clear typed typed'\n");
            sb.Append("  ").Append(string.Join(" <;> ", names.Select(n => "cases " + n))).Append(" <;>\n");
            sb.Append("    first\n");
            sb.Append("    | (exfalso; revert pre; decide +kernel)\n");
            sb.Append("    | exact Cil.checkAt_sound (fuel := Extracted.bound) (by decide +kernel) pre\n");

            return new Result(sb.ToString(), "bool-cases");
        }

        /// <summary>
        /// Finite strategy for [Transition]: for each pair of state and action a separate auxiliary theorem
        /// that executes the extracted method and decides the postcondition; pairs outside
        /// the precondition are proven to be such. The main theorem reduces every admissible input
        /// to exactly one of these cases.
        /// </summary>
        private static Result Transition(int states, int actions)
        {
            string Any(string value, int count) => string.Join(" ∨ ", Enumerable.Range(0, count).Select(k => value + ".toInt = " + k));
            string Names(string name, int count) => string.Join("|", Enumerable.Repeat(name, count));
            var pre = new StringBuilder();
            pre.Append("/-- The guarantee for a single pair of state and action. -/\n");
            pre.Append("private def Case (s a : BitVec 32) : Prop :=\n");
            pre.Append("  Holds [Val.int32 s, Val.int32 a] none contract.requires →\n");
            pre.Append("  ∃ result,\n");
            pre.Append("    (∃ fuel, Cil.run Extracted.method ([Val.int32 s, Val.int32 a].map Val.toSVal) fuel 0 [] = .returned result.toSVal) ∧\n");
            pre.Append("    result.ty = contract.returns ∧ Holds [Val.int32 s, Val.int32 a] (some result) contract.ensures\n\n");
            var sb = new StringBuilder();
            sb.Append("  intro args typed pre\n");
            sb.Append("  have typed' : args.map Val.ty = [.int32, .int32] := typed\n");
            sb.Append("  obtain ⟨p0, p1, rfl⟩ : ∃ p0 p1 : BitVec 32, args = [.int32 p0, .int32 p1] := by\n");
            sb.Append("    match args, typed' with\n");
            sb.Append("    | [.int32 p0, .int32 p1], _ => exact ⟨p0, p1, rfl⟩\n");
            sb.Append("  have bounds := pre\n");
            sb.Append("  simp only [contract] at bounds\n");
            sb.Append("  sel_unfold at bounds\n");
            sb.Append("  have hs : ").Append(Any("p0", states)).Append(" := by omega\n");
            sb.Append("  have ha : ").Append(Any("p1", actions)).Append(" := by omega\n");
            sb.Append("  rcases hs with ").Append(Names("hs", states)).Append('\n');
            for (var s = 0; s < states; s++)
            {
                sb.Append("  · obtain rfl := eq_ofInt_32 hs\n");
                sb.Append("    rcases ha with ").Append(Names("ha", actions)).Append('\n');
                for (var a = 0; a < actions; a++)
                {
                    var name = "c_" + s + "_" + a;
                    pre.Append("private theorem ").Append(name).Append(" : Case (BitVec.ofInt 32 ").Append(s).Append(") (BitVec.ofInt 32 ").Append(a).Append(") := by\n");
                    pre.Append("  first\n");
                    pre.Append("  | (intro pre; exfalso; revert pre; decide +kernel)\n");
                    pre.Append("  | exact fun pre => Cil.checkAt_sound (fuel := Extracted.bound) (by decide +kernel) pre\n\n");
                    sb.Append("    · obtain rfl := eq_ofInt_32 ha; exact ").Append(name).Append(" pre\n");
                }
            }

            return new Result(sb.ToString(), "transition-cases", pre.ToString());
        }
    }
}
