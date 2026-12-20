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
    /// Drei allgemeine Verfahren, gewaehlt nach der Signatur: Pfade (long, int und bool gemischt;
    /// Vergleiche mit Parametern und Konstanten, <c>&amp;&amp;</c>, <c>||</c>, <c>!</c>, gepruefte Addition,
    /// Subtraktion und Multiplikation mit einer Konstanten), alle Belegungen (nur bool) und alle
    /// Paare aus Zustand und Aktion ([Transition]). Alles andere wird mit Grund abgelehnt.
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

        private enum Kind
        {
            Int64,
            Int32,
            Bool,
        }

        private abstract class Node
        {
        }

        /// <summary>Eine Fallunterscheidung: Wahrheitswert eines Parameters, Kleiner-Vergleich oder Gleichheit.</summary>
        private sealed class Branch : Node
        {
            public int BoolParameter = -1;
            public bool Equality;
            public Term Left = null!;
            public Term Right = null!;
            public Node WhenTrue = null!;
            public Node WhenFalse = null!;

            public string Key => BoolParameter >= 0 ? "b" + BoolParameter : (Equality ? "eq:" : "lt:") + Left.Int + "|" + Right.Int;
        }

        private sealed class Leaf : Node
        {
            public Term? Value;
            public bool Truth;
        }

        /// <summary>Ein ganzzahliger Ausdruck: als Bitvektor (Zeuge) und als ganze Zahl (fuer omega).</summary>
        private sealed class Term
        {
            public Kind Kind;
            public string Bits = "";
            public string Int = "";
            public bool IsLiteral;
            public List<Step> Steps = new List<Step>();
        }

        /// <summary>Eine gepruefte Rechenoperation, fuer die der Beweis Ueberlauffreiheit zeigen muss.</summary>
        private sealed class Step
        {
            public string Operator = "";
            public string Lemma = "";
            public string ToInt = "";
            public Term Left = null!;
            public Term Right = null!;
            public Term Whole = null!;
        }

        private sealed class Unsupported : System.Exception
        {
            public Unsupported(string message)
                : base(message)
            {
            }
        }

        private sealed class Builder
        {
            public readonly Dictionary<string, string> Literals = new Dictionary<string, string>();
            public IMethodSymbol Method = null!;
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
                || !Known(method.ReturnType, out var returns)
                || method.Parameters.Any(p => !Known(p.Type, out _) || p.RefKind != RefKind.None))
            {
                return new Result(null, "die Automatik behandelt statische Methoden mit ein bis sechs Parametern vom Typ long, int oder bool und einer solchen Rueckgabe");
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

            var builder = new Builder { Method = method };
            Node tree;
            try
            {
                var block = body.BlockBody ?? body.ExpressionBody ?? throw new Unsupported("die Methode hat keinen Rumpf");
                tree = Statements(builder, block.Operations.ToList(), 0, returns);
            }
            catch (Unsupported e)
            {
                return new Result(null, e.Message);
            }

            var kinds = method.Parameters.Select(p => { Known(p.Type, out var k); return k; }).ToList();
            var n = kinds.Count;
            string Carrier(Kind k) => k == Kind.Int64 ? "BitVec 64" : k == Kind.Int32 ? "BitVec 32" : "Bool";
            string Tag(Kind k) => k == Kind.Int64 ? ".int64" : k == Kind.Int32 ? ".int32" : ".bool";
            var names = string.Join(", ", Enumerable.Range(0, n).Select(i => "p" + i));
            var binders = string.Join(" ", Enumerable.Range(0, n).Select(i => "(p" + i + " : " + Carrier(kinds[i]) + ")"));
            var values = string.Join(", ", Enumerable.Range(0, n).Select(i => Tag(kinds[i]) + " p" + i));
            var sb = new StringBuilder();
            sb.Append("  intro args typed pre\n");
            sb.Append("  have typed' : args.map Val.ty = [").Append(string.Join(", ", kinds.Select(Tag))).Append("] := typed\n");
            sb.Append("  obtain ⟨").Append(names).Append(", rfl⟩ : ∃ ").Append(binders).Append(", args = [").Append(values).Append("] := by\n");
            sb.Append("    match args, typed' with\n");
            sb.Append("    | [").Append(values).Append("], _ => exact ⟨").Append(names).Append(", rfl⟩\n");
            sb.Append("  clear typed typed'\n");
            for (var i = 0; i < n; i++)
            {
                if (kinds[i] != Kind.Bool)
                {
                    sb.Append("  have r").Append(i).Append(" := toInt_range_").Append(kinds[i] == Kind.Int64 ? "64" : "32").Append(" p").Append(i).Append('\n');
                }
            }

            var literal = 0;
            foreach (var entry in builder.Literals)
            {
                sb.Append("  have l").Append(literal++).Append(" : ").Append(entry.Key).Append(".toInt = ").Append(entry.Value).Append(" := by decide\n");
            }

            var counter = 0;
            var leaves = 0;
            var literals = string.Join(", ", Enumerable.Range(0, builder.Literals.Count).Select(i => "l" + i));
            EmitBooleans(sb, tree, 1, kinds, 0, new Dictionary<string, bool>(), literals, ref counter, ref leaves);
            if (leaves > 256)
            {
                return new Result(null, "die Methode hat mehr als 256 Pfade");
            }

            return new Result(sb.ToString(), null, "pfade");
        }

        private static bool Known(ITypeSymbol type, out Kind kind)
        {
            switch (type.SpecialType)
            {
                case SpecialType.System_Int64:
                    kind = Kind.Int64;
                    return true;
                case SpecialType.System_Int32:
                    kind = Kind.Int32;
                    return true;
                case SpecialType.System_Boolean:
                    kind = Kind.Bool;
                    return true;
                default:
                    kind = Kind.Bool;
                    return false;
            }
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

        private static Node Statements(Builder builder, List<IOperation> statements, int index, Kind returns)
        {
            if (index >= statements.Count)
            {
                throw new Unsupported("ein Pfad der Methode endet ohne Rueckgabe");
            }

            switch (statements[index])
            {
                case IReturnOperation ret when ret.ReturnedValue != null:
                    return Returned(builder, ret.ReturnedValue, returns);
                case IExpressionStatementOperation spec when spec.Operation is IInvocationOperation call
                    && call.TargetMethod.ContainingType?.Name == "Spec" && call.TargetMethod.ContainingNamespace?.ToDisplayString() == "Sizzle":
                    // Die Regel selbst; bedingte Aufrufe stehen nicht in der DLL.
                    return Statements(builder, statements, index + 1, returns);
                case IBlockOperation block:
                    return Statements(builder, block.Operations.Concat(statements.Skip(index + 1)).ToList(), 0, returns);
                case IConditionalOperation branch:
                    var rest = statements.Skip(index + 1).ToList();
                    var whenTrue = Statements(builder, new[] { branch.WhenTrue }.Concat(rest).ToList(), 0, returns);
                    var whenFalse = Statements(builder, (branch.WhenFalse is null ? rest : new[] { branch.WhenFalse }.Concat(rest)).ToList(), 0, returns);
                    return Condition(builder, branch.Condition, whenTrue, whenFalse);
                default:
                    throw new Unsupported("die Anweisung '" + Show(statements[index]) + "' liegt ausserhalb der Automatik");
            }
        }

        private static Node Returned(Builder builder, IOperation operation, Kind returns)
        {
            operation = Strip(operation);
            if (operation is IConditionalOperation choice && choice.WhenFalse != null && !operation.ConstantValue.HasValue)
            {
                return Condition(builder, choice.Condition, Returned(builder, choice.WhenTrue, returns), Returned(builder, choice.WhenFalse, returns));
            }

            if (returns == Kind.Bool)
            {
                return Condition(builder, operation, new Leaf { Truth = true }, new Leaf { Truth = false });
            }

            var term = Arithmetic(builder, operation);
            if (term.Kind != returns)
            {
                throw new Unsupported("die Rueckgabe '" + Show(operation) + "' wird im Typ umgewandelt");
            }

            return new Leaf { Value = term };
        }

        private static Term Arithmetic(Builder builder, IOperation operation)
        {
            operation = Strip(operation);
            if (operation.ConstantValue.HasValue && operation.Type != null && Known(operation.Type, out var constantKind) && constantKind != Kind.Bool)
            {
                var number = System.Convert.ToInt64(operation.ConstantValue.Value, CultureInfo.InvariantCulture);
                var width = constantKind == Kind.Int64 ? "64" : "32";
                var text = number.ToString(CultureInfo.InvariantCulture);
                var bits = "(" + (number < 0 ? "(" + text + ")" : text) + " : BitVec " + width + ")";
                var value = number < 0 ? "(" + text + ")" : text;
                builder.Literals[bits] = value;
                return new Term { Kind = constantKind, Bits = bits, Int = value, IsLiteral = true };
            }

            switch (operation)
            {
                case IParameterReferenceOperation parameter when Known(parameter.Parameter.Type, out var kind) && kind != Kind.Bool
                    && SymbolEqualityComparer.Default.Equals(parameter.Parameter.ContainingSymbol, builder.Method):
                    var p = "p" + parameter.Parameter.Ordinal;
                    return new Term { Kind = kind, Bits = p, Int = p + ".toInt" };
                case IBinaryOperation binary when binary.OperatorKind == BinaryOperatorKind.Add || binary.OperatorKind == BinaryOperatorKind.Subtract
                    || binary.OperatorKind == BinaryOperatorKind.Multiply:
                    if (!binary.IsChecked)
                    {
                        throw new Unsupported("'" + Show(binary) + "' rechnet ohne checked; die Automatik behandelt nur gepruefte Arithmetik");
                    }

                    var left = Arithmetic(builder, binary.LeftOperand);
                    var right = Arithmetic(builder, binary.RightOperand);
                    if (left.Kind != right.Kind)
                    {
                        throw new Unsupported("'" + Show(binary) + "' mischt int und long");
                    }

                    var multiply = binary.OperatorKind == BinaryOperatorKind.Multiply;
                    if (multiply && !left.IsLiteral && !right.IsLiteral)
                    {
                        throw new Unsupported("'" + Show(binary) + "' multipliziert zwei Variablen; die Automatik behandelt nur die Multiplikation mit einer Konstanten");
                    }

                    var name = multiply ? "mul" : binary.OperatorKind == BinaryOperatorKind.Add ? "add" : "sub";
                    var sign = multiply ? " * " : binary.OperatorKind == BinaryOperatorKind.Add ? " + " : " - ";
                    var whole = new Term { Kind = left.Kind, Bits = "(" + left.Bits + sign + right.Bits + ")", Int = "(" + left.Int + sign + right.Int + ")" };
                    whole.Steps.AddRange(left.Steps);
                    whole.Steps.AddRange(right.Steps);
                    whole.Steps.Add(new Step
                    {
                        Operator = sign,
                        Lemma = "CIL.checkedValues_" + name + "_signed_i" + (left.Kind == Kind.Int64 ? "64" : "32"),
                        ToInt = "BitVec.toInt_" + name,
                        Left = left,
                        Right = right,
                        Whole = whole,
                    });
                    return whole;
                default:
                    throw new Unsupported("der Ausdruck '" + Show(operation) + "' liegt ausserhalb der Automatik");
            }
        }

        private static Node Condition(Builder builder, IOperation condition, Node whenTrue, Node whenFalse)
        {
            condition = Strip(condition);
            if (condition.ConstantValue.HasValue && condition.ConstantValue.Value is bool constant)
            {
                return constant ? whenTrue : whenFalse;
            }

            switch (condition)
            {
                case IUnaryOperation not when not.OperatorKind == UnaryOperatorKind.Not:
                    return Condition(builder, not.Operand, whenFalse, whenTrue);
                case IParameterReferenceOperation flag when flag.Parameter.Type.SpecialType == SpecialType.System_Boolean
                    && SymbolEqualityComparer.Default.Equals(flag.Parameter.ContainingSymbol, builder.Method):
                    return new Branch { BoolParameter = flag.Parameter.Ordinal, WhenTrue = whenTrue, WhenFalse = whenFalse };
                case IConditionalOperation choice when choice.WhenFalse != null:
                    return Condition(builder, choice.Condition,
                        Condition(builder, choice.WhenTrue, whenTrue, whenFalse),
                        Condition(builder, choice.WhenFalse, whenTrue, whenFalse));
                case IBinaryOperation both when both.OperatorKind == BinaryOperatorKind.ConditionalAnd:
                    return Condition(builder, both.LeftOperand, Condition(builder, both.RightOperand, whenTrue, whenFalse), whenFalse);
                case IBinaryOperation either when either.OperatorKind == BinaryOperatorKind.ConditionalOr:
                    return Condition(builder, either.LeftOperand, whenTrue, Condition(builder, either.RightOperand, whenTrue, whenFalse));
                case IBinaryOperation same when (same.OperatorKind == BinaryOperatorKind.Equals || same.OperatorKind == BinaryOperatorKind.NotEquals)
                    && same.LeftOperand.Type?.SpecialType == SpecialType.System_Boolean:
                    var equal = same.OperatorKind == BinaryOperatorKind.Equals;
                    return Condition(builder, same.LeftOperand,
                        Condition(builder, same.RightOperand, equal ? whenTrue : whenFalse, equal ? whenFalse : whenTrue),
                        Condition(builder, same.RightOperand, equal ? whenFalse : whenTrue, equal ? whenTrue : whenFalse));
                case IBinaryOperation compare:
                    var left = Operand(builder, compare.LeftOperand);
                    var right = Operand(builder, compare.RightOperand);
                    if (left.Kind != right.Kind)
                    {
                        throw new Unsupported("der Vergleich '" + Show(condition) + "' mischt int und long");
                    }

                    switch (compare.OperatorKind)
                    {
                        case BinaryOperatorKind.LessThan:
                            return new Branch { Left = left, Right = right, WhenTrue = whenTrue, WhenFalse = whenFalse };
                        case BinaryOperatorKind.GreaterThan:
                            return new Branch { Left = right, Right = left, WhenTrue = whenTrue, WhenFalse = whenFalse };
                        case BinaryOperatorKind.GreaterThanOrEqual:
                            return new Branch { Left = left, Right = right, WhenTrue = whenFalse, WhenFalse = whenTrue };
                        case BinaryOperatorKind.LessThanOrEqual:
                            return new Branch { Left = right, Right = left, WhenTrue = whenFalse, WhenFalse = whenTrue };
                        case BinaryOperatorKind.Equals:
                        case BinaryOperatorKind.NotEquals:
                            // Die Variable steht links, damit die Gleichung die Form der Ausfuehrung hat.
                            var swap = left.IsLiteral && !right.IsLiteral;
                            var isEqual = compare.OperatorKind == BinaryOperatorKind.Equals;
                            return new Branch
                            {
                                Equality = true,
                                Left = swap ? right : left,
                                Right = swap ? left : right,
                                WhenTrue = isEqual ? whenTrue : whenFalse,
                                WhenFalse = isEqual ? whenFalse : whenTrue,
                            };
                        default:
                            throw new Unsupported("der Vergleich '" + Show(condition) + "' liegt ausserhalb der Automatik");
                    }

                default:
                    throw new Unsupported("die Bedingung '" + Show(condition) + "' liegt ausserhalb der Automatik");
            }
        }

        private static Term Operand(Builder builder, IOperation operation)
        {
            var term = Arithmetic(builder, operation);
            return term.Steps.Count == 0
                ? term
                : throw new Unsupported("der Operand '" + Show(operation) + "' rechnet innerhalb eines Vergleichs");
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
                    case IConversionOperation conversion when conversion.Conversion.IsIdentity && !operation.ConstantValue.HasValue:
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

        /// <summary>Unterscheidet zuerst alle Wahrheitswerte unter den Parametern; danach sind sie konkret.</summary>
        private static void EmitBooleans(StringBuilder sb, Node tree, int depth, List<Kind> kinds, int from, Dictionary<string, bool> known, string literals, ref int counter, ref int leaves)
        {
            var next = kinds.FindIndex(from, k => k == Kind.Bool);
            if (next < 0)
            {
                var pad = new string(' ', depth * 2);
                sb.Append(pad).Append("simp only [contract] at pre\n");
                sb.Append(pad).Append("sz_unfold at pre\n");
                sb.Append(pad).Append("sz_facts at pre\n");
                Emit(sb, tree, depth, new List<string>(), known, literals, ref counter, ref leaves);
                return;
            }

            var indent = new string(' ', depth * 2);
            sb.Append(indent).Append("cases p").Append(next).Append('\n');
            foreach (var value in new[] { false, true })
            {
                sb.Append(indent).Append("·\n");
                known["b" + next] = value;
                EmitBooleans(sb, tree, depth + 2, kinds, next + 1, known, literals, ref counter, ref leaves);
            }

            known.Remove("b" + next);
        }

        private static void Emit(StringBuilder sb, Node node, int depth, List<string> facts, Dictionary<string, bool> known, string literals, ref int counter, ref int leaves)
        {
            var pad = new string(' ', depth * 2);
            if (node is Branch branch)
            {
                if (known.TryGetValue(branch.Key, out var decided))
                {
                    Emit(sb, decided ? branch.WhenTrue : branch.WhenFalse, depth, facts, known, literals, ref counter, ref leaves);
                    return;
                }

                if (branch.BoolParameter >= 0)
                {
                    throw new System.InvalidOperationException("Wahrheitswerte sind vor den Pfaden unterschieden.");
                }

                var c = "c" + counter;
                var d = "d" + counter++;
                string l = branch.Left.Int, r = branch.Right.Int;
                sb.Append(pad).Append("by_cases ").Append(c).Append(" : ").Append(l).Append(branch.Equality ? " = " : " < ").Append(r).Append('\n');
                foreach (var value in new[] { true, false })
                {
                    sb.Append(pad).Append("· have ").Append(d).Append(" : ");
                    if (branch.Equality)
                    {
                        var equation = branch.Left.Bits + " = " + branch.Right.Bits;
                        sb.Append(value
                            ? equation + " := BitVec.eq_of_toInt_eq (by omega)"
                            : "¬ " + equation + " := fun h => " + c + " (by have e := congrArg BitVec.toInt h; omega)");
                    }
                    else
                    {
                        sb.Append(value ? "¬ " + r + " ≤ " + l : r + " ≤ " + l).Append(" := by omega");
                    }

                    sb.Append('\n');
                    facts.Add(c);
                    facts.Add(d);
                    known[branch.Key] = value;
                    Emit(sb, value ? branch.WhenTrue : branch.WhenFalse, depth + 1, facts, known, literals, ref counter, ref leaves);
                    facts.RemoveRange(facts.Count - 2, 2);
                }

                known.Remove(branch.Key);
                return;
            }

            leaves++;
            var leaf = (Leaf)node;
            var reduce = literals.Length == 0 ? "omega" : "first | omega | (simp only [" + literals + "]; omega)";
            var all = new List<string>(facts);
            sb.Append(pad).Append("first\n");
            sb.Append(pad).Append("| (exfalso; omega)\n");
            sb.Append(pad).Append("| (skip\n");
            var inner = pad + "   ";
            string witness;
            if (leaf.Value is null)
            {
                witness = ".bool " + (leaf.Truth ? "true" : "false");
            }
            else
            {
                var width = leaf.Value.Kind == Kind.Int64 ? "63" : "31";
                var index = 0;
                var values = new List<string>();
                foreach (var step in leaf.Value.Steps)
                {
                    var sum = step.Left.Bits + ".toInt" + step.Operator + step.Right.Bits + ".toInt";
                    var rewrite = "simp only [" + string.Join(", ", new[] { "Int.bmod_def" }.Concat(values)) + "]";
                    sb.Append(inner).Append("have f").Append(index).Append(" : -2 ^ ").Append(width).Append(" ≤ ").Append(sum).Append(" ∧ ").Append(sum).Append(" < 2 ^ ").Append(width)
                        .Append(" := by ").Append(reduce).Append("\n");
                    sb.Append(inner).Append("have k").Append(index).Append(" := ").Append(step.Lemma).Append(" f").Append(index).Append('\n');
                    sb.Append(inner).Append("have v").Append(index).Append(" : ").Append(step.Whole.Bits).Append(".toInt = ").Append(sum).Append(" := by\n");
                    sb.Append(inner).Append("  rw [").Append(step.ToInt).Append("]; ").Append(rewrite).Append("; ").Append(reduce).Append("\n");
                    if (literals.Length > 0)
                    {
                        sb.Append(inner).Append("try simp only [").Append(literals).Append("] at v").Append(index).Append('\n');
                    }

                    all.Add("k" + index);
                    values.Add("v" + index);
                    index++;
                }

                witness = (leaf.Value.Kind == Kind.Int64 ? ".int64 " : ".int32 ") + leaf.Value.Bits;
            }

            var list = string.Join(", ", all);
            sb.Append(inner).Append("refine ⟨CIL.executionBound Extracted.program 0, ?_, ").Append(witness).Append(", ?run, rfl, ?post⟩\n");
            sb.Append(inner).Append("case run => cil_checked_steps [").Append(list).Append("]; try rfl\n");
            sb.Append(inner).Append("case post =>\n");
            sb.Append(inner).Append("  simp only [contract]\n");
            sb.Append(inner).Append("  sz_unfold\n");
            sb.Append(inner).Append("  first\n");
            sb.Append(inner).Append("  | (sz_arith; done)\n");
            sb.Append(inner).Append("  | (simp [").Append(string.Join(", ", facts)).Append("] <;> omega)\n");
            sb.Append(inner).Append("  | omega)\n");
        }
    }
}
