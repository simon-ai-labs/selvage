using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using Selvage.Cli.Answers;

namespace Selvage.Cli.Pipeline;

/// <summary>
/// Answers what somebody has to know who writes the first rule for a method. It names facts of the signature and the body and asks questions; what must hold it does not say.
/// </summary>
public static class MethodBriefing
{
    /// <summary>The names an ambiguous one is answered with.</summary>
    private const int MaxNames = 10;

    /// <summary>
    /// The method of that name. The name may leave out the parameters and what stands before the last parts, as long as one method remains; for a property it is the property, or one of its accessors.
    /// </summary>
    public static (MethodForecast? Method, string? Code, string? Problem) Find(IReadOnlyList<MethodForecast> methods, string name)
    {
        ArgumentNullException.ThrowIfNull(methods);
        ArgumentNullException.ThrowIfNull(name);
        var wanted = string.Concat(name.Where(c => !char.IsWhiteSpace(c)));
        var found = methods.Where(m => Forms(m).Any(f => f == wanted)).ToList();
        if (found.Count == 0)
        {
            found = [.. methods.Where(m => Forms(m).Any(f => f.EndsWith("." + wanted, StringComparison.Ordinal)))];
        }

        return found switch
        {
            [var one] => (one, null, null),
            [] => (null, Codes.TargetNotFound, $"The project has no method with a body that is called '{name}'. 'selvage candidates' lists the names."),
            _ => (null, Codes.TargetAmbiguous, $"'{name}' is the name of {found.Count} methods; write one of them in full: {string.Join(", ", found.Take(MaxNames).Select(m => m.Method))}{(found.Count > MaxNames ? ", …" : "")}."),
        };
    }

    /// <summary>The full name, the one without parameters, and for an accessor the one of its property.</summary>
    private static IEnumerable<string> Forms(MethodForecast method)
    {
        var full = string.Concat(method.Method.Where(c => !char.IsWhiteSpace(c)));
        yield return full;
        if (full.IndexOf('(', StringComparison.Ordinal) is > 0 and var open)
        {
            yield return full[..open];
        }
        else if (method.Symbol?.AssociatedSymbol is IPropertySymbol)
        {
            yield return full[..full.LastIndexOf('.')];
        }
    }

    /// <param name="compilation">The project the forecast was made from.</param>
    /// <param name="directory">The directory to which the files are named relatively.</param>
    public static MethodAnswer Of(Compilation compilation, MethodForecast forecast, string directory)
    {
        ArgumentNullException.ThrowIfNull(compilation);
        ArgumentNullException.ThrowIfNull(forecast);
        var answer = new MethodAnswer
        {
            Tool = MethodAnswer.ToolName, Scope = AnswerScope.Method, Method = forecast.Method, Verdict = forecast.Verdict, Place = forecast.Place, Signals = forecast.Signals,
            Reason = forecast.Reason, ReasonPlace = forecast.ReasonPlace, Change = forecast.Change, Summary = Summary(forecast), Next = Next(forecast),
        };
        if (forecast.Verdict is not (CandidateVerdict.Readable or CandidateVerdict.SmallChange))
        {
            return answer;
        }

        // The forecast was made from the optimised form, whose symbols belong to another compilation than these trees.
        var syntax = forecast.Symbol!.DeclaringSyntaxReferences[0].GetSyntax();
        var model = compilation.GetSemanticModel(syntax.SyntaxTree);
        var method = (IMethodSymbol)(syntax is ArrowExpressionClauseSyntax { Parent: PropertyDeclarationSyntax property } ? ((IPropertySymbol)model.GetDeclaredSymbol(property)!).GetMethod : model.GetDeclaredSymbol(syntax))!;
        var code = MethodSignalsReader.Within(model.GetOperation(syntax)!, [.. AttributeContracts.SpecCalls(model, syntax)]).ToList();
        var written = code.Select(MethodSignalsReader.Target).OfType<ISymbol>().Distinct(SymbolEqualityComparer.Default).Select(s => s!.Name).ToList();
        var thrown = code.OfType<IThrowOperation>().Select(t => Unconverted(t.Exception)?.Type).OfType<ITypeSymbol>().Distinct(SymbolEqualityComparer.Default).Select(t => t!.ToMinimalDisplayString(model, syntax.SpanStart)).ToList();
        var loops = code.OfType<ILoopOperation>().Where(l => l.Syntax is ForStatementSyntax or WhileStatementSyntax or DoStatementSyntax || GoesThrough(l))
            .Select(l => new LoopFrame(ForecastPlace.Of(l.Syntax.GetLocation().GetLineSpan(), directory), l is IForEachLoopOperation
                ? ["Spec.Invariant((int passed) => <<condition: what holds each time the loop decides whether to go on, when it has gone through this number of entries>>);"]
                : ["Spec.Invariant(() => <<condition: what holds each time the loop decides whether to go on>>);", "Spec.Decreases(() => <<number: never negative and smaller after each pass>>);"])).ToList();
        var names = ClauseNames.Of(compilation, method);
        return answer with
        {
            MayName = names,
            Strategy = Strategy(method, loops.Count),
            Frame = new MethodFrame("[Verify]", Clauses(method, model, syntax, written, thrown), loops, HasBlock(syntax) ? null : "The clauses are the first statements of a block. Rewrite the body behind => as a block first."),
            Assumed = Assumed(method, names),
            AskUser = Questions(method, forecast.Signals, written, thrown),
        };
    }

    /// <summary>A <c>foreach</c> that is described (ADR-80). It needs no <c>Spec.Decreases</c>: it ends with the last entry.</summary>
    private static bool GoesThrough(ILoopOperation loop) => loop is IForEachLoopOperation each && Unconverted(each.Collection)?.Type is IArrayTypeSymbol { IsSZArray: true }
        or INamedTypeSymbol { MetadataName: "List`1" or "IReadOnlyList`1", ContainingNamespace.Name: "Generic", DeclaringSyntaxReferences.IsEmpty: true };

    private static IOperation? Unconverted(IOperation? operation) => operation is IConversionOperation { IsImplicit: true } conversion ? conversion.Operand : operation;

    private static bool HasBlock(SyntaxNode syntax) => syntax is BaseMethodDeclarationSyntax { Body: not null } or AccessorDeclarationSyntax { Body: not null };

    private static string Summary(MethodForecast forecast) => forecast.Verdict switch
    {
        CandidateVerdict.HasRule => $"{forecast.Method} has a rule already.",
        CandidateVerdict.NotUseful => $"{forecast.Method} only hands on a value or is written by the compiler; a rule would say nothing.",
        CandidateVerdict.Outside => $"{forecast.Method} cannot carry a rule as it is.",
        CandidateVerdict.SmallChange => $"{forecast.Method} can carry a rule after a small change.",
        _ => $"{forecast.Method} can carry a rule. Whether a certain rule can be shown to hold is not known before it is built.",
    };

    private static NextStep Next(MethodForecast forecast) => forecast.Verdict switch
    {
        CandidateVerdict.HasRule => new NextStep(NextKind.RunBuild, "Run dotnet build; it checks the rule."),
        CandidateVerdict.NotUseful => new NextStep(NextKind.AskUser, "Choose a method that decides or calculates something."),
        CandidateVerdict.Outside => new NextStep(NextKind.SplitMethod, "Move the decision into a method of its own over plain values, and ask about that one."),
        CandidateVerdict.SmallChange => new NextStep(NextKind.CorrectCode, "Make the change that is named, then ask the questions and fill the frame."),
        _ => new NextStep(NextKind.AskUser, "Ask the questions, then fill the holes of the frame from the answers and run dotnet build."),
    };

    private static List<string> Clauses(IMethodSymbol method, SemanticModel model, SyntaxNode syntax, List<string> written, List<string> thrown)
    {
        var lines = new List<string> { "Spec.Requires(<<condition: what every caller guarantees; leave the line out if every input is allowed>>);" };
        if (method.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == "Selvage.TransitionAttribute"))
        {
            lines.Add("Spec.Step(<<number: the next state for each state and action>>);");
            return lines;
        }

        lines.AddRange(thrown.Select(t => $"Spec.Throws<{t}>(<<condition: which inputs are refused with it>>);"));
        var head = method.ReturnsVoid ? "Spec.Ensures(() => " : $"Spec.Ensures(({method.ReturnType.ToMinimalDisplayString(model, syntax.SpanStart)} result) => ";
        lines.Add(head + (method.ReturnsVoid ? "<<condition: what holds afterwards>>);" : "<<condition: what the result is, for every allowed input>>);"));
        lines.AddRange(written.Select(w => $"{head}<<condition: what {w} is afterwards, compared with Spec.Old({w})>>);"));
        return lines;
    }

    private static LikelyStrategy Strategy(IMethodSymbol method, int loops)
    {
        if (AutoProof.For(method) is not null)
        {
            return new LikelyStrategy("cases", "The inputs are few enough to go through one by one.");
        }

        if (method is { IsStatic: true, Parameters: [{ Type.SpecialType: SpecialType.System_Boolean or SpecialType.System_Byte or SpecialType.System_SByte }] })
        {
            return new LikelyStrategy("cases", $"The type of {method.Parameters[0].Name} has at most {SmallRanges.MaxCases} values, and each can be run.");
        }

        return loops > 0 ? new LikelyStrategy("loop", "The method has a loop, so every loop needs an invariant and, unless it is a foreach, a number that gets smaller.")
            : new LikelyStrategy("paths", "Every way through the method is followed, with the inputs left open.");
    }

    private static List<string> Assumed(IMethodSymbol method, IReadOnlyList<ClauseName> names)
    {
        var assumed = new List<string> { "Every caller keeps Spec.Requires. Nothing checks it at run time." };
        if (names.Any(n => n.ChangesInTheCall))
        {
            assumed.Add("No other thread and no reflection changes the objects during the call.");
        }

        if (!method.IsStatic)
        {
            assumed.Add("The method is called with an object and not with null.");
        }

        return assumed;
    }

    /// <summary>What the code cannot answer. Each question has a cause in the signature or the body.</summary>
    private static List<string> Questions(IMethodSymbol method, MethodSignals signals, List<string> written, List<string> thrown)
    {
        var questions = new List<string> { method.ReturnsVoid ? "What does the requirement say must hold after the call?" : "What does the requirement say the result is, for every input? The code may be wrong." };
        questions.AddRange(method.Parameters.Where(p => p.Type.IsReferenceType || p.Type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T).Select(p => $"May {p.Name} be null, and what happens then?"));
        questions.AddRange(method.Parameters.Where(p => p.Type.SpecialType is SpecialType.System_Single or SpecialType.System_Double).Select(p => $"May {p.Name} be NaN or infinite, and what happens then?"));
        questions.AddRange(written.Select(w => $"What must {w} be afterwards, and when does it stay as it was?"));
        questions.AddRange(thrown.Select(t => $"Which inputs must be refused with {t}?"));
        if (signals.UncheckedArithmetic > 0)
        {
            questions.Add("How large can the numbers get? An overflow in this method wraps around without an error.");
        }

        if (signals.ComparisonsWithConstants > 0)
        {
            questions.Add("Which limits does the requirement name? The numbers in the code are not evidence for them.");
        }

        if (method is { IsStatic: true, ReturnType.SpecialType: SpecialType.System_Int32, Parameters: [{ Type.SpecialType: SpecialType.System_Int32 }, { Type.SpecialType: SpecialType.System_Int32 }] })
        {
            questions.Add("Is this the next state of a workflow with states and actions counted from 0? Then [Transition] and Spec.Step describe it.");
        }

        return questions;
    }
}
