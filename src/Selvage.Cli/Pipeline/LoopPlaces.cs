using System.Globalization;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using Selvage.Backend.Lean;
using Selvage.Evidence;
using Selvage.Frontend.Ir;

namespace Selvage.Cli.Pipeline;

/// <summary>
/// Where the loops of the source text are in the IL, and where their variables are kept. Nothing here is trusted: a wrong place gives a proof
/// file that Lean does not accept, never one about something else.
/// </summary>
public static class LoopPlaces
{
    /// <summary>
    /// The offset at which every loop decides whether to go on, in the order of the IL. A loop is what a jump back encloses. Where the code before it
    /// jumps into it, that is where the condition stands; otherwise it starts with its body.
    /// </summary>
    public static IReadOnlyList<int> Heads(ProgramMethod method)
    {
        ArgumentNullException.ThrowIfNull(method);
        var code = method.Code.Instructions;
        var back = code.SelectMany(i => Hints.Successors(i).Where(t => t <= i.Offset).Select(t => (Start: t, End: i.Offset))).GroupBy(e => e.Start, e => e.End);
        return back.OrderBy(b => b.Key).Select(b => code.FirstOrDefault(i => i.Next == b.Key) is { Op: ProgramOp.Core, Core: CilOp.Br } entry && entry.Operand > b.Key && entry.Operand <= b.Max()
            ? (int)entry.Operand : b.Key).ToList();
    }

    /// <summary>The places for the loops of the source text, or why there are none. Names of variables come from the PDB of the DLL.</summary>
    public static (IReadOnlyList<LoopPlace>? Places, string? Problem) Find(string dll, ProgramMethod method, IReadOnlyList<IrLoop> loops)
    {
        ArgumentNullException.ThrowIfNull(loops);
        var heads = Heads(method);
        if (heads.Count != loops.Count)
        {
            return (null, $"the compiler made {Text(heads.Count)} loops of the {Text(loops.Count)} in the source text of {method.Name}");
        }

        var names = new List<(int Start, int End, string Name, int Slot)>();
        if (loops.Any(l => l.Locals.Count > 0) && !Hints.Symbols(dll, pdb =>
            {
                foreach (var scope in pdb.GetLocalScopes((MethodDefinitionHandle)MetadataTokens.EntityHandle(method.Token)).Select(pdb.GetLocalScope))
                {
                    names.AddRange(scope.GetLocalVariables().Select(pdb.GetLocalVariable).Select(v => (scope.StartOffset, scope.EndOffset, pdb.GetString(v.Name), v.Index)));
                }
            }))
        {
            return (null, "Spec.Invariant names local variables, and there is no PDB next to the DLL that says where they are kept");
        }

        var places = new List<LoopPlace>();
        foreach (var (loop, head) in loops.Zip(heads))
        {
            var slots = new List<int>();
            foreach (var local in loop.Locals)
            {
                var kept = names.Where(n => n.Name == local && n.Start <= head && head < n.End).OrderByDescending(n => n.Start).ToList();
                if (kept.Count == 0)
                {
                    return (null, $"the DLL does not keep the variable {local} that Spec.Invariant or Spec.Decreases names");
                }

                slots.Add(kept[0].Slot);
            }

            places.Add(new LoopPlace(head, slots));
        }

        return (places, null);
    }

    private static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);
}
