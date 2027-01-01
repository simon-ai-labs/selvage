using Microsoft.CodeAnalysis.Operations;

namespace Selvage.Cli.Pipeline;

/// <summary>Counts what the source text of a method shows (<see cref="MethodSignals"/>).</summary>
internal static class MethodSignalsReader
{
    /// <param name="method">The method with its body.</param>
    /// <param name="clauses">The calls that are its rule; what stands in them does not count.</param>
    public static MethodSignals Read(IOperation method, HashSet<SyntaxNode> clauses)
    {
        int branches = 0, constants = 0, isChecked = 0, isUnchecked = 0, throws = 0;
        var written = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        foreach (var operation in Within(method, clauses))
        {
            branches += Branches(operation);
            constants += ComparesWithConstant(operation) ? 1 : 0;
            throws += operation is IThrowOperation ? 1 : 0;
            if (Arithmetic(operation) is { } overflowThrows)
            {
                (isChecked, isUnchecked) = overflowThrows ? (isChecked + 1, isUnchecked) : (isChecked, isUnchecked + 1);
            }

            if (Target(operation) is { } target)
            {
                written.Add(target);
            }
        }

        return new MethodSignals { Branches = branches, ComparisonsWithConstants = constants, CheckedArithmetic = isChecked, UncheckedArithmetic = isUnchecked, Throws = throws, FieldsWritten = written.Count };
    }

    /// <summary>Everything the method does, without its rule, in the order of the source text.</summary>
    public static IEnumerable<IOperation> Within(IOperation method, HashSet<SyntaxNode> clauses)
    {
        var open = new Stack<IOperation>([method]);
        while (open.TryPop(out var operation))
        {
            if (clauses.Contains(operation.Syntax))
            {
                continue;
            }

            yield return operation;
            foreach (var child in operation.ChildOperations.Reverse())
            {
                open.Push(child);
            }
        }
    }

    /// <summary>Whether the body does nothing but return a field or put a value it was given into one.</summary>
    public static bool HandsOnAField(IOperation method)
    {
        var body = method switch
        {
            IMethodBodyOperation whole => whole.BlockBody ?? whole.ExpressionBody,
            _ => method as IBlockOperation,
        };
        if (body is null)
        {
            // An accessor without a body, which the compiler writes.
            return true;
        }

        return body.Operations is [var only] && only switch
        {
            IReturnOperation { ReturnedValue: IFieldReferenceOperation { Field.IsConst: false } } => true,
            IExpressionStatementOperation { Operation: ISimpleAssignmentOperation { Target: IFieldReferenceOperation, Value: IParameterReferenceOperation } } => true,
            _ => false,
        };
    }

    private static int Branches(IOperation operation) => operation switch
    {
        IConditionalOperation or ILoopOperation or ICoalesceOperation or ICoalesceAssignmentOperation or IConditionalAccessOperation or ICatchClauseOperation => 1,
        IBinaryOperation { OperatorKind: BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr } => 1,
        ISwitchCaseOperation section => section.Clauses.Any(c => c is IDefaultCaseClauseOperation) ? 0 : 1,
        ISwitchExpressionArmOperation arm => arm.Pattern is IDiscardPatternOperation ? 0 : 1,
        _ => 0,
    };

    private static bool ComparesWithConstant(IOperation operation) => operation switch
    {
        IBinaryOperation { OperatorKind: >= BinaryOperatorKind.Equals and <= BinaryOperatorKind.GreaterThan } binary => IsConstant(binary.LeftOperand) != IsConstant(binary.RightOperand),
        IConstantPatternOperation constant => IsConstant(constant.Value),
        IRelationalPatternOperation => true,
        ISingleValueCaseClauseOperation clause => IsConstant(clause.Value),
        _ => false,
    };

    private static bool IsConstant(IOperation operation) => operation.ConstantValue is { HasValue: true, Value: not null };

    /// <summary>Whether an overflow of the operator throws; null for anything but <c>+ - *</c>, <c>++</c> and <c>--</c> on numbers.</summary>
    private static bool? Arithmetic(IOperation operation) => operation switch
    {
        { ConstantValue.HasValue: true } => null,
        IBinaryOperation { OperatorKind: BinaryOperatorKind.Add or BinaryOperatorKind.Subtract or BinaryOperatorKind.Multiply } binary when IsNumber(binary.Type) => binary.IsChecked,
        ICompoundAssignmentOperation { OperatorKind: BinaryOperatorKind.Add or BinaryOperatorKind.Subtract or BinaryOperatorKind.Multiply } compound when IsNumber(compound.Type) => compound.IsChecked,
        IIncrementOrDecrementOperation step => step.IsChecked,
        _ => null,
    };

    private static bool IsNumber(ITypeSymbol? type) => type?.SpecialType is >= SpecialType.System_SByte and <= SpecialType.System_Double;

    /// <summary>The field or the property of an object that the operation writes.</summary>
    public static ISymbol? Target(IOperation operation) => (operation switch
    {
        IAssignmentOperation assignment => assignment.Target,
        IIncrementOrDecrementOperation step => step.Target,
        _ => null,
    }) switch
    {
        IFieldReferenceOperation field => field.Field,
        IPropertyReferenceOperation property => property.Property,
        _ => null,
    };
}
