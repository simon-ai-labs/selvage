namespace Selvage.Frontend.Ir
{
    /// <summary>
    /// What the source text says about a loop. It only helps the proof and is no part of the contract: Lean proves the same rule with it, whatever
    /// it says. The roots of its places are the arguments of the call, or from <see cref="Current"/> on the parameters as they are at the
    /// loop, or from <see cref="Local"/> on <see cref="Locals"/>.
    /// </summary>
    public sealed class IrLoop
    {
        public const int Current = 1000;
        public const int Local = 2000;

        public IrLoop(IReadOnlyList<IrObservation> observations, IReadOnlyList<string> locals, IrExpr invariant, IrExpr measure)
        {
            Observations = observations; Locals = locals; Invariant = invariant; Measure = measure;
        }

        public IReadOnlyList<IrObservation> Observations { get; }

        /// <summary>The names of the local variables. Where the assembly keeps them is not known here.</summary>
        public IReadOnlyList<string> Locals { get; }
        public IrExpr Invariant { get; }

        /// <summary>An <c>Int64</c>.</summary>
        public IrExpr Measure { get; }

        /// <summary>The keyword of the loop, the conditions of its <c>Spec.Invariant</c> and the number of its <c>Spec.Decreases</c> in the source text. Only a message reads them.</summary>
        public Microsoft.CodeAnalysis.Location? Place { get; set; }
        public IReadOnlyList<Microsoft.CodeAnalysis.Location> InvariantPlaces { get; set; } = new Microsoft.CodeAnalysis.Location[0];
        public Microsoft.CodeAnalysis.Location? MeasurePlace { get; set; }
    }
}
