using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Sizzle.Frontend.Emit
{
    /// <summary>
    /// Erzeugt den Lean-Beweis einer Vertragsregel aus dem Rumpf der C#-Methode, damit der Anwender
    /// keinen Beweis schreibt. Der Rumpf dient nur als Wegweiser (Fallunterscheidungen und Zeugen);
    /// bewiesen wird ueber die aus der DLL extrahierten Instruktionen, und Lean prueft das Ergebnis.
    /// Ein falscher Wegweiser ergibt deshalb nie einen falschen Nachweis, sondern einen offenen Beweis.
    ///
    /// Abgedeckt ist bewusst wenig: statische Methoden ueber <c>long</c>, deren Rumpf aus Vergleichen
    /// von Parametern, Verzweigungen und je Rueckgabe hoechstens einer geprueften Addition oder
    /// Subtraktion von Parametern besteht. Alles andere wird mit Grund abgelehnt.
    /// </summary>
    public static class AutoProof
    {
        public sealed class Result
        {
            internal Result(string? proof, string? reason, string strategy = "", string preamble = "")
            {
                Proof = proof;
                Reason = reason;
                Strategy = strategy;
                Preamble = preamble;
            }

            /// <summary>Hilfssaetze, die vor dem Satz stehen (je Fall einer bei endlichen Verfahren).</summary>
            public string Preamble { get; }

            /// <summary>Name des gewaehlten allgemeinen Verfahrens.</summary>
            public string Strategy { get; }

            /// <summary>Der Taktikblock unter <c>theorem required : contract.Obligation Extracted.program 0 := by</c>.</summary>
            public string? Proof { get; }

            /// <summary>Warum die Automatik die Methode nicht abdeckt.</summary>
            public string? Reason { get; }
        }

        private abstract class Node
        {
        }

        private sealed class Branch : Node
        {
            public string Less = "";
            public Node WhenLess = null!;
            public Node Otherwise = null!;
        }

        private sealed class Leaf : Node
        {
            public string Witness = "";
            public string Value = "";
            public string? CheckedLemma;
            public string? ToIntLemma;
        }

        private sealed class Unsupported : System.Exception
        {
            public Unsupported(string message)
                : base(message)
            {
            }
        }

        public static Result For(IMethodSymbol method, Compilation compilation)
        {
            if (method.IsStatic && method.GetAttributes().FirstOrDefault(a => a.AttributeClass?.Name == "TransitionAttribute"
                    && a.AttributeClass.ContainingNamespace?.ToDisplayString() == "Sizzle") is AttributeData transition
                && method.Parameters.Length == 2 && method.Parameters.All(p => p.Type.SpecialType == SpecialType.System_Int32)
                && method.ReturnType.SpecialType == SpecialType.System_Int32)
            {
                int Number(string key) => transition.NamedArguments.Where(a => a.Key == key).Select(a => a.Value.Value as int? ?? 0).FirstOrDefault();
                return Transition(Number("StateCount"), Number("ActionCount"));
            }

            if (method.IsStatic && method.Parameters.Length >= 1 && method.Parameters.Length <= 6
                && method.ReturnType.SpecialType == SpecialType.System_Boolean
                && method.Parameters.All(p => p.Type.SpecialType == SpecialType.System_Boolean && p.RefKind == RefKind.None))
            {
                return Booleans(method.Parameters.Length);
            }

            if (!method.IsStatic || method.Parameters.Length == 0 || method.Parameters.Length > 6
                || method.ReturnType.SpecialType != SpecialType.System_Int64
                || method.Parameters.Any(p => p.Type.SpecialType != SpecialType.System_Int64 || p.RefKind != RefKind.None))
            {
                return new Result(null, "die Automatik behandelt bisher statische Methoden mit long-Parametern und long-Rueckgabe");
            }

            var reference = method.DeclaringSyntaxReferences.FirstOrDefault();
            if (reference is null)
            {
                return new Result(null, "der Quelltext der Methode ist nicht verfuegbar");
            }

            var syntax = reference.GetSyntax();
            if (!(compilation.GetSemanticModel(syntax.SyntaxTree).GetOperation(syntax) is IMethodBodyOperation body))
            {
                return new Result(null, "der Rumpf der Methode ist nicht lesbar");
            }

            Node tree;
            try
            {
                var block = body.BlockBody ?? body.ExpressionBody ?? throw new Unsupported("die Methode hat keinen Rumpf");
                tree = Statements(block.Operations.ToList(), 0);
            }
            catch (Unsupported e)
            {
                return new Result(null, e.Message);
            }

            var n = method.Parameters.Length;
            var names = string.Join(" ", Enumerable.Range(0, n).Select(i => "p" + i));
            var values = string.Join(", ", Enumerable.Range(0, n).Select(i => ".int64 p" + i));
            var types = string.Join(", ", Enumerable.Repeat(".int64", n));
            var sb = new StringBuilder();
            sb.Append("  intro args typed pre\n");
            sb.Append("  have typed' : args.map Val.ty = [").Append(types).Append("] := typed\n");
            sb.Append("  obtain ⟨").Append(names.Replace(" ", ", ")).Append(", rfl⟩ : ∃ ").Append(names).Append(" : BitVec 64, args = [").Append(values).Append("] := by\n");
            sb.Append("    match args, typed' with\n");
            sb.Append("    | [").Append(values).Append("], _ => exact ⟨").Append(names.Replace(" ", ", ")).Append(", rfl⟩\n");
            sb.Append("  simp only [contract] at pre\n");
            sb.Append("  sz_unfold at pre\n");
            for (var i = 0; i < n; i++)
            {
                sb.Append("  have r").Append(i).Append(" := toInt_range_64 p").Append(i).Append('\n');
            }

            sb.Append("  sz_facts at pre\n");

            var counter = 0;
            Emit(sb, tree, 1, new List<string>(), n, ref counter);
            return new Result(sb.ToString(), null, "long-pfade");
        }

        /// <summary>
        /// Endliches Verfahren fuer Wahrheitswerte: alle Belegungen der Parameter werden einzeln auf
        /// den extrahierten Instruktionen ausgefuehrt und die Nachbedingung je Fall entschieden.
        /// Der Rumpf der C#-Methode wird dafuer nicht gelesen.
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
            foreach (var witness in new[] { "true", "false" })
            {
                sb.Append("    | (refine ⟨CIL.executionBound Extracted.program 0, ?_, .bool ").Append(witness).Append(", ?run, rfl, ?post⟩\n");
                sb.Append("       case run => cil_checked_steps []; try rfl\n");
                sb.Append("       case post => decide +kernel)\n");
            }

            return new Result(sb.ToString(), null, "bool-faelle");
        }

        /// <summary>
        /// Endliches Verfahren fuer [Transition]: je Paar aus Zustand und Aktion ein eigener Hilfssatz,
        /// der die extrahierte Methode ausfuehrt und die Nachbedingung entscheidet; Paare ausserhalb
        /// der Vorbedingung werden als solche nachgewiesen. Der Hauptsatz fuehrt jede zulaessige Eingabe
        /// auf genau einen dieser Faelle zurueck.
        /// </summary>
        private static Result Transition(int states, int actions)
        {
            if (states < 1 || states > 64 || actions < 1 || actions > 64)
            {
                return new Result(null, "[Transition] braucht 1 bis 64 Zustaende und Aktionen");
            }

            string Any(string value, int count) => string.Join(" ∨ ", Enumerable.Range(0, count).Select(k => value + ".toInt = " + k));
            string Names(string name, int count) => string.Join("|", Enumerable.Repeat(name, count));
            var pre = new StringBuilder();
            pre.Append("/-- Die Zusage fuer ein einzelnes Paar aus Zustand und Aktion. -/\n");
            pre.Append("private def Case (s a : BitVec 32) : Prop :=\n");
            pre.Append("  Holds [Val.int32 s, Val.int32 a] none contract.requires →\n");
            pre.Append("  ∃ fuel final result,\n");
            pre.Append("    invoke Extracted.program fuel 0 ([Val.int32 s, Val.int32 a].map Val.toCil) Memory.empty = .ok (final, [result.toCil]) ∧\n");
            pre.Append("    result.ty = contract.returns ∧ Holds [Val.int32 s, Val.int32 a] (some result) contract.ensures\n\n");
            var sb = new StringBuilder();
            sb.Append("  intro args typed pre\n");
            sb.Append("  have typed' : args.map Val.ty = [.int32, .int32] := typed\n");
            sb.Append("  obtain ⟨p0, p1, rfl⟩ : ∃ p0 p1 : BitVec 32, args = [.int32 p0, .int32 p1] := by\n");
            sb.Append("    match args, typed' with\n");
            sb.Append("    | [.int32 p0, .int32 p1], _ => exact ⟨p0, p1, rfl⟩\n");
            sb.Append("  have bounds := pre\n");
            sb.Append("  simp only [contract] at bounds\n");
            sb.Append("  sz_unfold at bounds\n");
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
                    pre.Append("  | (intro _\n");
                    pre.Append("     refine ⟨CIL.executionBound Extracted.program 0, ?_, .int32 ?_, ?run, rfl, ?post⟩\n");
                    pre.Append("     case run => cil_checked_steps []; try rfl\n");
                    pre.Append("     case post => decide +kernel)\n\n");
                    sb.Append("    · obtain rfl := eq_ofInt_32 ha; exact ").Append(name).Append(" pre\n");
                }
            }

            return new Result(sb.ToString(), null, "transition-faelle", pre.ToString());
        }

        private static Node Statements(List<IOperation> statements, int index)
        {
            if (index >= statements.Count)
            {
                throw new Unsupported("ein Pfad der Methode endet ohne Rueckgabe");
            }

            switch (statements[index])
            {
                case IReturnOperation ret when ret.ReturnedValue != null:
                    return Expression(ret.ReturnedValue);
                case IExpressionStatementOperation spec when spec.Operation is IInvocationOperation call
                    && call.TargetMethod.ContainingType?.Name == "Spec" && call.TargetMethod.ContainingNamespace?.ToDisplayString() == "Sizzle":
                    // Die Regel selbst; bedingte Aufrufe stehen nicht in der DLL.
                    return Statements(statements, index + 1);
                case IBlockOperation block:
                    return Statements(block.Operations.Concat(statements.Skip(index + 1)).ToList(), 0);
                case IConditionalOperation branch:
                    var rest = statements.Skip(index + 1).ToList();
                    var whenTrue = Statements(new[] { branch.WhenTrue }.Concat(rest).ToList(), 0);
                    var whenFalse = Statements((branch.WhenFalse is null ? rest : new[] { branch.WhenFalse }.Concat(rest)).ToList(), 0);
                    return Condition(branch.Condition, whenTrue, whenFalse);
                default:
                    throw new Unsupported("die Anweisung '" + Show(statements[index]) + "' liegt ausserhalb der Automatik");
            }
        }

        private static Node Expression(IOperation operation)
        {
            operation = Strip(operation);
            switch (operation)
            {
                case IConditionalOperation choice when choice.WhenFalse != null:
                    return Condition(choice.Condition, Expression(choice.WhenTrue), Expression(choice.WhenFalse));
                case IParameterReferenceOperation parameter:
                    var p = "p" + parameter.Parameter.Ordinal;
                    return new Leaf { Witness = p, Value = p + ".toInt" };
                case ILiteralOperation literal when literal.ConstantValue.HasValue && literal.ConstantValue.Value is long number:
                    var text = number.ToString(CultureInfo.InvariantCulture);
                    return new Leaf { Witness = number < 0 ? "(BitVec.ofInt 64 (" + text + "))" : "(" + text + " : BitVec 64)", Value = number < 0 ? "(" + text + ")" : text };
                case IBinaryOperation binary when binary.OperatorKind == BinaryOperatorKind.Add || binary.OperatorKind == BinaryOperatorKind.Subtract:
                    if (!binary.IsChecked)
                    {
                        throw new Unsupported("'" + Show(binary) + "' rechnet ohne checked; die Automatik behandelt nur gepruefte Arithmetik");
                    }

                    var left = Operand(binary.LeftOperand);
                    var right = Operand(binary.RightOperand);
                    var add = binary.OperatorKind == BinaryOperatorKind.Add;
                    var sign = add ? " + " : " - ";
                    return new Leaf
                    {
                        Witness = left + sign + right,
                        Value = left + ".toInt" + sign + right + ".toInt",
                        CheckedLemma = add ? "CIL.checkedValues_add_signed_i64" : "CIL.checkedValues_sub_signed_i64",
                        ToIntLemma = add ? "BitVec.toInt_add" : "BitVec.toInt_sub",
                    };
                default:
                    throw new Unsupported("der Ausdruck '" + Show(operation) + "' liegt ausserhalb der Automatik");
            }
        }

        private static Node Condition(IOperation condition, Node whenTrue, Node whenFalse)
        {
            condition = Strip(condition);
            if (!(condition is IBinaryOperation compare))
            {
                throw new Unsupported("die Bedingung '" + Show(condition) + "' liegt ausserhalb der Automatik");
            }

            var left = Operand(compare.LeftOperand) + ".toInt";
            var right = Operand(compare.RightOperand) + ".toInt";
            switch (compare.OperatorKind)
            {
                case BinaryOperatorKind.LessThan:
                    return new Branch { Less = left + " < " + right, WhenLess = whenTrue, Otherwise = whenFalse };
                case BinaryOperatorKind.GreaterThan:
                    return new Branch { Less = right + " < " + left, WhenLess = whenTrue, Otherwise = whenFalse };
                case BinaryOperatorKind.GreaterThanOrEqual:
                    return new Branch { Less = left + " < " + right, WhenLess = whenFalse, Otherwise = whenTrue };
                case BinaryOperatorKind.LessThanOrEqual:
                    return new Branch { Less = right + " < " + left, WhenLess = whenFalse, Otherwise = whenTrue };
                default:
                    throw new Unsupported("der Vergleich '" + Show(condition) + "' liegt ausserhalb der Automatik");
            }
        }

        private static string Operand(IOperation operation)
        {
            operation = Strip(operation);
            return operation is IParameterReferenceOperation parameter
                ? "p" + parameter.Parameter.Ordinal
                : throw new Unsupported("der Operand '" + Show(operation) + "' ist kein Parameter");
        }

        private static IOperation Strip(IOperation operation)
        {
            while (true)
            {
                switch (operation)
                {
                    case IParenthesizedOperation parenthesized:
                        operation = parenthesized.Operand;
                        continue;
                    case IConversionOperation conversion when conversion.Conversion.IsIdentity:
                        operation = conversion.Operand;
                        continue;
                    default:
                        return operation;
                }
            }
        }

        private static string Show(IOperation operation)
        {
            var text = operation.Syntax.ToString();
            return text.Length > 60 ? text.Substring(0, 60) + "..." : text;
        }

        private static void Emit(StringBuilder sb, Node node, int depth, List<string> conditions, int arity, ref int counter)
        {
            var pad = new string(' ', depth * 2);
            if (node is Branch branch)
            {
                var name = "c" + counter++;
                sb.Append(pad).Append("by_cases ").Append(name).Append(" : ").Append(branch.Less).Append('\n');
                conditions.Add(name);
                sb.Append(pad).Append("·\n");
                Emit(sb, branch.WhenLess, depth + 2, conditions, arity, ref counter);
                sb.Append(pad).Append("·\n");
                Emit(sb, branch.Otherwise, depth + 2, conditions, arity, ref counter);
                conditions.RemoveAt(conditions.Count - 1);
                return;
            }

            var leaf = (Leaf)node;
            var arguments = string.Join(", ", Enumerable.Range(0, arity).Select(i => ".scalar (.i64 p" + i + ")"));
            var facts = new List<string>(conditions);
            sb.Append(pad).Append("obtain ⟨final, result, run, value⟩ : ∃ final, ∃ result : BitVec 64,\n");
            sb.Append(pad).Append("    invoke Extracted.program (CIL.executionBound Extracted.program 0) 0 [").Append(arguments).Append("] Memory.empty =\n");
            sb.Append(pad).Append("      .ok (final, [.scalar (.i64 result)]) ∧ result.toInt = ").Append(leaf.Value).Append(" := by\n");
            if (leaf.CheckedLemma != null)
            {
                sb.Append(pad).Append("  have fits : -2 ^ 63 ≤ ").Append(leaf.Value).Append(" ∧ ").Append(leaf.Value).Append(" < 2 ^ 63 := by omega\n");
                sb.Append(pad).Append("  have checked := ").Append(leaf.CheckedLemma).Append(" fits\n");
                facts.Add("checked");
            }

            sb.Append(pad).Append("  refine ⟨?_, ").Append(leaf.Witness).Append(", ?run, ?value⟩\n");
            sb.Append(pad).Append("  case run => cil_checked_steps [").Append(string.Join(", ", facts)).Append("]\n");
            sb.Append(pad).Append("  case value => ").Append(leaf.ToIntLemma != null
                ? "rw [" + leaf.ToIntLemma + "]; simp only [Int.bmod_def]; omega"
                : "first | rfl | simp | omega").Append('\n');
            sb.Append(pad).Append("refine ⟨_, final, .int64 result, run, rfl, ?_⟩\n");
            sb.Append(pad).Append("simp only [contract]\n");
            sb.Append(pad).Append("sz_unfold\n");
            sb.Append(pad).Append("sz_arith\n");
        }
    }
}
