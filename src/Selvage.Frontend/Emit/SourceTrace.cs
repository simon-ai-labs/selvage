using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Selvage.Frontend.Emit
{
    /// <summary>
    /// Explains a counterexample in the source text: which return the input reaches, which
    /// postcondition the returned value violates and, for [Transition], via which sequence of
    /// actions the state is reached from the start. For this the C# text of the method is evaluated for
    /// the concrete input. This is a reading aid for the message, not evidence:
    /// the rule is refuted by the execution of the DLL.
    /// </summary>
    public sealed class SourceTrace
    {
        public sealed class Place
        {
            public string File = "";
            public int Line;
            public int Column;
            public string Text = "";
        }

        public sealed class Explanation
        {
            /// <summary>The return that the input reaches in the source text.</summary>
            public Place? Return;

            /// <summary>The first postcondition that the returned value violates.</summary>
            public Place? Clause;

            /// <summary>The expected value, if it can be determined unambiguously.</summary>
            public string? Expected;

            /// <summary>For [Transition]: the actions from the initial state to the counterexample.</summary>
            public string? Sequence;
        }

        private sealed class Stop : Exception
        {
        }

        private readonly IMethodSymbol method;
        private readonly IBlockOperation body;
        private readonly List<IAnonymousFunctionOperation> ensures = new List<IAnonymousFunctionOperation>();
        private IOperation? step;
        private IAnonymousFunctionOperation? state;
        private int initial = -1, states, actions;

        private SourceTrace(IMethodSymbol method, IBlockOperation body)
        {
            this.method = method;
            this.body = body;
        }

        public IReadOnlyList<string> ParameterNames => method.Parameters.Select(p => p.Name).ToList();

        public static SourceTrace? For(IMethodSymbol method, Compilation compilation)
        {
            var syntax = method.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax();
            if (syntax is null || !(compilation.GetSemanticModel(syntax.SyntaxTree).GetOperation(syntax) is IMethodBodyOperation whole))
            {
                return null;
            }

            var block = whole.BlockBody ?? whole.ExpressionBody;
            if (block is null)
            {
                return null;
            }

            var trace = new SourceTrace(method, block);
            foreach (var call in block.Operations.OfType<IExpressionStatementOperation>().Select(s => s.Operation).OfType<IInvocationOperation>())
            {
                if (call.TargetMethod.ContainingType?.Name != "Spec" || call.TargetMethod.ContainingNamespace?.ToDisplayString() != "Selvage" || call.Arguments.Length != 1)
                {
                    continue;
                }

                var argument = Unwrap(call.Arguments[0].Value);
                switch (call.TargetMethod.Name)
                {
                    case "Ensures" when argument is IAnonymousFunctionOperation lambda:
                        trace.ensures.Add(lambda);
                        break;
                    case "State" when argument is IAnonymousFunctionOperation valid:
                        trace.state = valid;
                        break;
                    case "Step":
                        trace.step = argument;
                        break;
                }
            }

            var transition = method.GetAttributes().FirstOrDefault(a => a.AttributeClass?.Name == "TransitionAttribute");
            if (transition != null)
            {
                int Number(string key) => transition.NamedArguments.Where(a => a.Key == key).Select(a => a.Value.Value as int? ?? 0).FirstOrDefault();
                trace.initial = Number("InitialState");
                trace.states = Number("StateCount");
                trace.actions = Number("ActionCount");
            }

            return trace;
        }

        /// <summary>Explains the input <paramref name="arguments"/> with the value returned by the DLL.</summary>
        public Explanation Explain(IReadOnlyList<string> arguments, string actual)
        {
            var explanation = new Explanation();
            if (arguments.Count != method.Parameters.Length)
            {
                return explanation;
            }

            var environment = new Dictionary<ISymbol, object>(SymbolEqualityComparer.Default);
            for (var i = 0; i < arguments.Count; i++)
            {
                var value = Parse(arguments[i], method.Parameters[i].Type);
                if (value is null)
                {
                    return explanation;
                }

                environment[method.Parameters[i]] = value;
            }

            try
            {
                var reached = Run(body.Operations, environment);
                if (reached != null)
                {
                    explanation.Return = At(reached.Syntax);
                }
            }
            catch (Stop)
            {
            }

            var delivered = Parse(actual, method.ReturnType);
            if (delivered is null)
            {
                return explanation;
            }

            if (step != null)
            {
                try
                {
                    var expected = Evaluate(step, environment);
                    if (!Equals(expected, delivered))
                    {
                        explanation.Clause = At(step.Syntax);
                        explanation.Expected = Display(method.ReturnType, Show(expected));
                    }
                }
                catch (Stop)
                {
                }
            }

            foreach (var clause in ensures)
            {
                if (explanation.Clause != null)
                {
                    break;
                }

                try
                {
                    if (Holds(clause, environment, delivered))
                    {
                        continue;
                    }

                    explanation.Clause = At(clause.Syntax);
                    if (delivered is bool flag && ensures.All(other => Holds(other, environment, !flag)))
                    {
                        explanation.Expected = Show(!flag);
                    }
                }
                catch (Stop)
                {
                }
            }

            if (initial >= 0 && step != null && environment[method.Parameters[0]] is long target && environment[method.Parameters[1]] is long last)
            {
                explanation.Sequence = Sequence((int)target, (int)last, Show(delivered));
            }

            return explanation;
        }

        private bool Holds(IAnonymousFunctionOperation clause, Dictionary<ISymbol, object> environment, object result)
        {
            var scope = new Dictionary<ISymbol, object>(environment, SymbolEqualityComparer.Default);
            scope[clause.Symbol.Parameters[0]] = result;
            var returned = Run(clause.Body.Operations, scope);
            return returned?.ReturnedValue != null && Evaluate(returned.ReturnedValue, scope) is bool holds && holds;
        }

        /// <summary>
        /// Shortest sequence of actions that, according to <c>Spec.Step</c>, leads from the initial state to the state of the
        /// counterexample. The successor state is in the lowest four bits of the expected value.
        /// </summary>
        private string? Sequence(int target, int last, string delivered)
        {
            if (states < 1 || states > 64 || actions < 1 || actions > 64 || target < 0 || target >= states)
            {
                return null;
            }

            int? Next(int from, int action)
            {
                var scope = new Dictionary<ISymbol, object>(SymbolEqualityComparer.Default)
                {
                    [method.Parameters[0]] = (long)from,
                    [method.Parameters[1]] = (long)action,
                };
                try
                {
                    if (state != null && !Holds(state, scope, (long)from))
                    {
                        return null;
                    }

                    var value = Evaluate(step!, scope);
                    return value is long wide && wide >= 0 ? (int)(wide < 16 ? wide : wide & 15) : (int?)null;
                }
                catch (Stop)
                {
                    return null;
                }
            }

            var previous = new Dictionary<int, (int From, int Action)>();
            var queue = new Queue<int>();
            queue.Enqueue(initial);
            var seen = new HashSet<int> { initial };
            while (queue.Count > 0 && !seen.Contains(target))
            {
                var from = queue.Dequeue();
                for (var action = 0; action < actions; action++)
                {
                    if (Next(from, action) is int to && to < states && seen.Add(to))
                    {
                        previous[to] = (from, action);
                        queue.Enqueue(to);
                    }
                }
            }

            if (!seen.Contains(target))
            {
                return null;
            }

            var steps = new List<string>();
            for (var at = target; at != initial; at = previous[at].From)
            {
                steps.Add(ActionName(previous[at].Action) + " -> state " + at);
            }

            steps.Reverse();
            return "start in state " + initial + (steps.Count == 0 ? "" : ", " + string.Join(", ", steps)) + ", then " + ActionName(last) + ": returns " + delivered;
        }

        /// <summary>The name of the constant with which the method compares the action, otherwise the number.</summary>
        private string ActionName(int action)
        {
            var parameter = method.Parameters[1];
            foreach (var compare in body.Descendants().OfType<IBinaryOperation>())
            {
                if (compare.OperatorKind != BinaryOperatorKind.Equals && compare.OperatorKind != BinaryOperatorKind.NotEquals)
                {
                    continue;
                }

                foreach (var (variable, constant) in new[] { (compare.LeftOperand, compare.RightOperand), (compare.RightOperand, compare.LeftOperand) })
                {
                    if (Unwrap(variable) is IParameterReferenceOperation reference && SymbolEqualityComparer.Default.Equals(reference.Parameter, parameter)
                        && Unwrap(constant) is IFieldReferenceOperation field && field.Field.HasConstantValue && field.Field.ConstantValue is int value && value == action)
                    {
                        return field.Field.Name;
                    }
                }
            }

            return "action " + action.ToString(CultureInfo.InvariantCulture);
        }

        private static IReturnOperation? Run(IEnumerable<IOperation> statements, Dictionary<ISymbol, object> environment)
        {
            foreach (var statement in statements)
            {
                switch (statement)
                {
                    case IReturnOperation returned:
                        return returned;
                    case IBlockOperation block:
                        if (Run(block.Operations, environment) is IReturnOperation inner)
                        {
                            return inner;
                        }

                        break;
                    case IConditionalOperation branch:
                        var taken = Evaluate(branch.Condition, environment) is bool yes && yes ? branch.WhenTrue : branch.WhenFalse;
                        if (taken != null && Run(new[] { taken }, environment) is IReturnOperation chosen)
                        {
                            return chosen;
                        }

                        break;
                    case IExpressionStatementOperation expression when expression.Operation is IInvocationOperation call
                        && call.TargetMethod.ContainingType?.Name == "Spec":
                        break;
                    default:
                        throw new Stop();
                }
            }

            return null;
        }

        private static object Evaluate(IOperation operation, Dictionary<ISymbol, object> environment)
        {
            operation = Unwrap(operation);
            if (operation.ConstantValue.HasValue)
            {
                switch (operation.ConstantValue.Value)
                {
                    case bool flag:
                        return flag;
                    case int narrow:
                        return (long)narrow;
                    case long wide:
                        return wide;
                }
            }

            switch (operation)
            {
                case IParameterReferenceOperation parameter when environment.TryGetValue(parameter.Parameter, out var value):
                    return value;
                case IConversionOperation conversion:
                    // Only what keeps the value; a narrowed or foreign value would lead to the wrong return.
                    var converted = Evaluate(conversion.Operand, environment);
                    return Binding.ContractBinder.MapType(conversion.Type) switch
                    {
                        Ir.IrType.Bool when converted is bool => converted,
                        Ir.IrType.Int32 when converted is long narrow && narrow >= int.MinValue && narrow <= int.MaxValue => converted,
                        Ir.IrType.Int64 when converted is long => converted,
                        _ => throw new Stop(),
                    };
                case IUnaryOperation not when not.OperatorKind == UnaryOperatorKind.Not:
                    return !(bool)Evaluate(not.Operand, environment);
                case IUnaryOperation minus when minus.OperatorKind == UnaryOperatorKind.Minus:
                    // Outside the range the DLL throws or wraps.
                    var operand = (long)Evaluate(minus.Operand, environment);
                    var least = Binding.ContractBinder.Underlying(minus.Type) == SpecialType.System_Int32 ? int.MinValue : long.MinValue;
                    return operand == least ? throw new Stop() : -operand;
                case IConditionalOperation choice when choice.WhenFalse != null:
                    return Evaluate((bool)Evaluate(choice.Condition, environment) ? choice.WhenTrue : choice.WhenFalse, environment);
                case IBinaryOperation binary:
                    if (binary.OperatorKind == BinaryOperatorKind.ConditionalAnd)
                    {
                        return (bool)Evaluate(binary.LeftOperand, environment) && (bool)Evaluate(binary.RightOperand, environment);
                    }

                    if (binary.OperatorKind == BinaryOperatorKind.ConditionalOr)
                    {
                        return (bool)Evaluate(binary.LeftOperand, environment) || (bool)Evaluate(binary.RightOperand, environment);
                    }

                    var left = Evaluate(binary.LeftOperand, environment);
                    var right = Evaluate(binary.RightOperand, environment);
                    if (left is bool a && right is bool b)
                    {
                        switch (binary.OperatorKind)
                        {
                            case BinaryOperatorKind.Equals:
                                return a == b;
                            case BinaryOperatorKind.NotEquals:
                                return a != b;
                        }

                        throw new Stop();
                    }

                    if (!(left is long x) || !(right is long y))
                    {
                        throw new Stop();
                    }

                    var narrowed = Binding.ContractBinder.Underlying(binary.Type) == SpecialType.System_Int32;
                    long Fit(long result) => narrowed && (result < int.MinValue || result > int.MaxValue) ? throw new Stop() : result;
                    try
                    {
                        switch (binary.OperatorKind)
                        {
                            case BinaryOperatorKind.Add:
                                return Fit(checked(x + y));
                            case BinaryOperatorKind.Subtract:
                                return Fit(checked(x - y));
                            case BinaryOperatorKind.Multiply:
                                return Fit(checked(x * y));
                            case BinaryOperatorKind.Equals:
                                return x == y;
                            case BinaryOperatorKind.NotEquals:
                                return x != y;
                            case BinaryOperatorKind.LessThan:
                                return x < y;
                            case BinaryOperatorKind.LessThanOrEqual:
                                return x <= y;
                            case BinaryOperatorKind.GreaterThan:
                                return x > y;
                            case BinaryOperatorKind.GreaterThanOrEqual:
                                return x >= y;
                        }
                    }
                    catch (OverflowException)
                    {
                        throw new Stop();
                    }

                    throw new Stop();
                default:
                    throw new Stop();
            }
        }

        private static IOperation Unwrap(IOperation operation)
        {
            while (true)
            {
                switch (operation)
                {
                    case IParenthesizedOperation parenthesized:
                        operation = parenthesized.Operand;
                        continue;
                    case IDelegateCreationOperation creation:
                        operation = creation.Target;
                        continue;
                    case IConversionOperation conversion when conversion.Conversion.IsIdentity || conversion.Operand is IAnonymousFunctionOperation:
                        operation = conversion.Operand;
                        continue;
                    default:
                        return operation;
                }
            }
        }

        private static object? Parse(string text, ITypeSymbol type)
        {
            if (type.SpecialType == SpecialType.System_Boolean)
            {
                return bool.TryParse(text, out var flag) ? flag : (object?)null;
            }

            return long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : (object?)null;
        }

        private static string Show(object value) => value is bool flag ? (flag ? "true" : "false") : Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";

        /// <summary>A parameter value for the reader: <c>Red (0)</c> for a named enum value, <c>7 (no name in Color)</c> for another one.</summary>
        public string DisplayArgument(int index, string value) => index < method.Parameters.Length ? Display(method.Parameters[index].Type, value) : value;

        /// <summary>The same for the returned value; the name of an exception stays as it is.</summary>
        public string DisplayResult(string value) => Display(method.ReturnType, value);

        private static string Display(ITypeSymbol type, string value)
        {
            if (type.TypeKind != TypeKind.Enum || !long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
            {
                return value;
            }

            var member = type.GetMembers().OfType<IFieldSymbol>().FirstOrDefault(f => f.HasConstantValue && Convert.ToInt64(f.ConstantValue, CultureInfo.InvariantCulture) == number);
            return member is null ? value + " (no name in " + type.Name + ")" : member.Name + " (" + value + ")";
        }

        private static Place At(SyntaxNode node)
        {
            var span = node.GetLocation().GetLineSpan();
            var text = string.Join(" ", node.ToString().Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));
            return new Place
            {
                File = span.Path,
                Line = span.StartLinePosition.Line + 1,
                Column = span.StartLinePosition.Character + 1,
                Text = text.Length > 120 ? text.Substring(0, 120) + "..." : text,
            };
        }
    }
}
