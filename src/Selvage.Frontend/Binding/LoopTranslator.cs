namespace Selvage.Frontend.Binding
{
    /// <summary>
    /// Translates <c>Spec.Invariant</c> and <c>Spec.Decreases</c>. In addition to what a postcondition may name there are the local variables. A
    /// parameter that the method assigns is read as it is at the loop; what was passed is <c>Spec.Old</c> of it.
    /// </summary>
    internal sealed partial class LoopTranslator : ObjectTranslator
    {
        private readonly HashSet<ISymbol> _assigned;
        private readonly IMethodSymbol _method;
        private readonly List<ISymbol> _locals = new List<ISymbol>();

        private LoopTranslator(IrTarget target, IMethodSymbol method, HashSet<ISymbol> assigned, System.Action<Diagnostic> report)
            : base(method.Name, target, method, report)
        {
            _assigned = assigned;
            _method = method;
        }

        /// <summary>True for a call whose place is a loop.</summary>
        [Verify]
        public static bool IsLoopClause(string name)
        {
            Spec.Ensures((bool r) => !r == (name != "Invariant" && name != "Decreases"));

            return name == "Invariant" || name == "Decreases";
        }

        /// <summary>
        /// The clauses of every loop of the method in the order of the source text, none if no loop has one, and <c>null</c> after a diagnostic.
        /// </summary>
        public static IReadOnlyList<IrLoop>? Read(SemanticModel model, SyntaxNode syntax, IMethodSymbol method, IReadOnlyList<InvocationExpressionSyntax> calls, System.Action<Diagnostic> report)
        {
            if (calls.Count == 0)
            {
                return [];
            }

            var loops = syntax.DescendantNodes(n => !(n is AnonymousFunctionExpressionSyntax || n is LocalFunctionStatementSyntax))
                .OfType<StatementSyntax>().Where(s => s is ForStatementSyntax || s is WhileStatementSyntax || s is DoStatementSyntax || s is CommonForEachStatementSyntax).ToList();
            var clauses = loops.ToDictionary(l => l, l => Leading(l).Where(calls.Contains).ToList());
            var complete = true;
            string Name(InvocationExpressionSyntax call) => AttributeContracts.CalledName(model, call);
            void Refuse(Location at, string why)
            {
                report(Diagnostic.Create(SelDiagnostics.IncompleteRule, at, method.Name, why));
                complete = false;
            }

            foreach (var call in calls.Except(clauses.Values.SelectMany(c => c)))
            {
                report(Diagnostic.Create(SelDiagnostics.MisplacedClause, call.GetLocation(), method.Name, Name(call), "the body of a for, foreach, while or do loop of the method itself"));
                complete = false;
            }

            foreach (var loop in loops)
            {
                if (loop.Ancestors().OfType<StatementSyntax>().Any(loops.Contains))
                {
                    Refuse(loop.GetFirstToken().GetLocation(), "a loop inside another one is not covered; Spec.Invariant and Spec.Decreases work for loops that follow each other");
                }
                else if (loop is CommonForEachStatementSyntax each && !IsCovered(model, each))
                {
                    Refuse(each.Expression.GetLocation(), "next to clauses at loops foreach is covered for an array with one dimension, a List<T> and an IReadOnlyList<T>, and for nothing else");
                }
                else if (loop is CommonForEachStatementSyntax && clauses[loop].Count(c => Name(c) == "Decreases") > 1)
                {
                    Refuse(loop.GetFirstToken().GetLocation(), "a foreach has at most one Spec.Decreases at the start of its body");
                }
                else if (!(loop is CommonForEachStatementSyntax) && clauses[loop].Count(c => Name(c) == "Decreases") != 1)
                {
                    Refuse(loop.GetFirstToken().GetLocation(), "every loop of the method needs exactly one Spec.Decreases at the start of its body");
                }
            }

            foreach (var call in clauses.Where(l => !(l.Key is CommonForEachStatementSyntax)).SelectMany(l => l.Value).Where(c => TakesPosition(model, c)))
            {
                Refuse(call.GetLocation(), "only a foreach has a number of entries it has gone through; in this loop Spec." + Name(call) + " expects a lambda without a parameter");
            }

            foreach (var call in calls.Where(c => !(c.ArgumentList.Arguments[0].Expression is LambdaExpressionSyntax { Body: ExpressionSyntax _ })))
            {
                Refuse(call.GetLocation(), "Spec." + Name(call) + " expects a lambda of the form () => " + (Name(call) == "Decreases" ? "number" : "condition"));
            }

            if (!complete)
            {
                return null;
            }

            // The binder of the rule reports the signature.
            if (ContractBinder.TargetOf(method) is not { } target)
            {
                return [];
            }

            var assigned = new HashSet<ISymbol>(model.GetOperation(syntax)!.Descendants().SelectMany(PathTranslator.Assigned).OfType<IParameterSymbol>(), SymbolEqualityComparer.Default);
            var preconditions = AttributeContracts.ContractCalls(model, syntax).Where(c => Name(c) == "Requires").Select(c => model.GetOperation(c)).OfType<IInvocationOperation>().Select(c => c.Arguments[0].Value).ToList();
            var read = new List<IrLoop>();
            foreach (var loop in loops)
            {
                var translator = new LoopTranslator(target, method, assigned, report);
                preconditions.ForEach(translator.Given);
                IrExpr? invariant = IrExpr.Bool(true), measure = null;
                if (loop is CommonForEachStatementSyntax each)
                {
                    translator.Enter(model, each);
                    invariant = translator.Between();
                }

                foreach (var call in clauses[loop])
                {
                    var value = translator.TranslateClauseAt((IInvocationOperation)model.GetOperation(call)!);
                    if (value is null)
                    {
                        complete = false;
                    }
                    else if (Name(call) == "Decreases")
                    {
                        measure = value;
                    }
                    else
                    {
                        invariant = invariant!.Kind == IrKind.Const ? value : IrExpr.Binary(IrOp.And, IrType.Bool, false, invariant, value);
                    }
                }

                if (IsTooDeep(invariant))
                {
                    report(TooManyClauses(loop.GetFirstToken().GetLocation(), method.Name));
                    complete = false;
                }

                if (complete)
                {
                    measure ??= translator.Left();
                    read.Add(new IrLoop(translator.Observations, translator._hidden.Concat(translator._locals.Select(l => l.Name)).ToList(), invariant!, measure)
                    {
                        Place = loop.GetFirstToken().GetLocation(),
                        InvariantPlaces = clauses[loop].Where(c => Name(c) != "Decreases").Select(Said).ToList(),
                        MeasurePlace = clauses[loop].Where(c => Name(c) == "Decreases").Select(Said).SingleOrDefault(),
                    });
                }
            }

            return complete ? read : null;
        }

        /// <summary>What stands behind <c>() =></c>.</summary>
        private static Location Said(InvocationExpressionSyntax clause) => ((LambdaExpressionSyntax)clause.ArgumentList.Arguments[0].Expression).Body.GetLocation();

        /// <summary>The calls that are the first statements of the body.</summary>
        private static IEnumerable<InvocationExpressionSyntax> Leading(StatementSyntax loop)
        {
            var body = loop is ForStatementSyntax f ? f.Statement : loop is WhileStatementSyntax w ? w.Statement : loop is DoStatementSyntax d ? d.Statement : ((CommonForEachStatementSyntax)loop).Statement;
            return (body as BlockSyntax)?.Statements.TakeWhile(s => s is ExpressionStatementSyntax { Expression: InvocationExpressionSyntax _ })
                .Select(s => (InvocationExpressionSyntax)((ExpressionStatementSyntax)s).Expression) ?? Enumerable.Empty<InvocationExpressionSyntax>();
        }

        protected override IrExpr? TranslateOne(IOperation op)
        {
            if (IsPosition(op))
            {
                return Passed;
            }

            if (IsEntry(op))
            {
                return RefuseEntry(op);
            }

            return Root(op) is { } root && ContractBinder.MapType(op.Type) is { } type ? Observe(IrObservation.Value(new IrPlace(root + FirstRoot, [], true), type)) : base.TranslateOne(op);
        }

        /// <summary>A reference in a local variable, or in a parameter that the method assigns, names the object as it is at the loop.</summary>
        protected override IrPlace? PlaceOf(IOperation op)
        {
            if (IsEntry(op))
            {
                RefuseEntry(op);
                return null;
            }

            if (Root(op) is not { } root)
            {
                return base.PlaceOf(op);
            }

            if (ContractBinder.HasEntries(op.Type, _method) || ContractBinder.IsText(op.Type) || ContractBinder.IsObjectClass(op.Type, _method.ContainingAssembly))
            {
                return new IrPlace(root + FirstRoot, [], false);
            }

            Unsupported(op.Syntax, Describe(op));
            return null;
        }

        /// <summary>The place of a variable as it is at the loop, or null for everything else.</summary>
        private int? Root(IOperation op) => op is ILocalReferenceOperation { ConstantValue: { HasValue: false } } local ? IrLoop.Local + _hidden.Length + Index(local.Local)
            : Changed(op) is { } parameter ? IrLoop.Current + Argument(parameter) : (int?)null;

        private IParameterSymbol? Changed(IOperation op) => op is IParameterReferenceOperation { Parameter: var p } && !ReadsOld && _assigned.Contains(p) ? p : null;

        private int Index(ISymbol local)
        {
            var known = _locals.FindIndex(l => SymbolEqualityComparer.Default.Equals(l, local));
            if (known < 0)
            {
                known = _locals.Count;
                _locals.Add(local);
            }

            return known;
        }
    }
}
