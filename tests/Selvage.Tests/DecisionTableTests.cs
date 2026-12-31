using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;
using Selvage.Backend.Lean;
using Selvage.Frontend.Ir;

namespace Selvage.Tests;

/// <summary>
/// Decisions that carry a rule of the self-verification (ADR-16) and that the other tests ask for some of their inputs only. Every table lists what must come out for every input, written down
/// without the code and without the rule, so that a rule that says the wrong thing together with its method is noticed too.
/// </summary>
[TestClass]
public sealed class DecisionTableTests
{
    private static readonly Assembly Backend = typeof(ProgramInstruction).Assembly;

    private static object? Call(Type type, string method, object? instance, params object?[] arguments)
        => type.GetMethods(BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Single(m => m.Name == method && m.GetParameters().Select(p => p.ParameterType).SequenceEqual(arguments.Select(a => a!.GetType()))).Invoke(instance, arguments);

    private static Type Bindings => typeof(IrOp).Assembly.GetTypes().Single(t => t.Name == "BindingDecisions");

    private static ProgramInstruction Instruction(ProgramOp op, CilOp core = default, long operand = 0) => new(0, op, core, operand, [], 1);

    // issue 163
    [TestMethod]
    public void AContractComputesOnlyInTheFourTypesWithoutACut()
    {
        (IrNumber, IrType)[] computed = [(IrNumber.Int32, IrType.Int32), (IrNumber.UInt32, IrType.UInt32), (IrNumber.Int64, IrType.Int64), (IrNumber.UInt64, IrType.UInt64)];
        foreach (var number in Enum.GetValues<IrNumber>().Where(n => n <= IrNumber.UInt64))
        {
            foreach (var type in Enum.GetValues<IrType>())
            {
                Assert.AreEqual(computed.Contains((number, type)), Call(Bindings, "ComputesIn", null, number, type), $"{number} in {type}");
            }
        }
    }

    // issue 163
    [TestMethod]
    public void EveryOperatorOfCSharpHasOneOfAContractOrNone()
    {
        var always = new Dictionary<BinaryOperatorKind, IrOp>
        {
            [BinaryOperatorKind.Add] = IrOp.Add, [BinaryOperatorKind.Subtract] = IrOp.Sub, [BinaryOperatorKind.Multiply] = IrOp.Mul, [BinaryOperatorKind.Divide] = IrOp.Div,
            [BinaryOperatorKind.Remainder] = IrOp.Rem, [BinaryOperatorKind.Equals] = IrOp.Eq, [BinaryOperatorKind.NotEquals] = IrOp.Ne, [BinaryOperatorKind.LessThan] = IrOp.Lt,
            [BinaryOperatorKind.LessThanOrEqual] = IrOp.Le, [BinaryOperatorKind.GreaterThan] = IrOp.Gt, [BinaryOperatorKind.GreaterThanOrEqual] = IrOp.Ge,
            [BinaryOperatorKind.ConditionalAnd] = IrOp.And, [BinaryOperatorKind.ConditionalOr] = IrOp.Or,
        };
        var ofIntegers = new Dictionary<BinaryOperatorKind, IrOp> { [BinaryOperatorKind.And] = IrOp.BitAnd, [BinaryOperatorKind.Or] = IrOp.BitOr, [BinaryOperatorKind.ExclusiveOr] = IrOp.BitXor };
        foreach (var kind in Enum.GetValues<BinaryOperatorKind>())
        {
            foreach (var integers in new[] { false, true })
            {
                IrOp? expected = always.TryGetValue(kind, out var op) || (integers && ofIntegers.TryGetValue(kind, out op)) ? op : null;
                Assert.AreEqual(expected, (IrOp?)Call(Bindings, "OperatorOf", null, kind, integers), $"{kind}, integers {integers}");
            }
        }
    }

    // issue 163
    [TestMethod]
    [DataRow(0L)]
    [DataRow(7L)]
    [DataRow(65535L)]
    public void AFilterKnowsWhichVariableAnInstructionReadsOrStores(long number)
    {
        // Parameters have the odd numbers, local variables the even ones.
        var read = new Dictionary<ProgramOp, long> { [ProgramOp.Ldarga] = (2 * number) + 1, [ProgramOp.Ldloca] = 2 * number, [ProgramOp.Ldloc] = 2 * number };
        var stored = new Dictionary<ProgramOp, long> { [ProgramOp.Ldarga] = (2 * number) + 1, [ProgramOp.Ldloca] = 2 * number, [ProgramOp.Starg] = (2 * number) + 1, [ProgramOp.Stloc] = 2 * number };
        foreach (var stores in new[] { false, true })
        {
            foreach (var op in Enum.GetValues<ProgramOp>().Where(o => o != ProgramOp.Core))
            {
                long? expected = (stores ? stored : read).TryGetValue(op, out var variable) ? variable : null;
                Assert.AreEqual(expected, (long?)Call(typeof(ProgramFilters), "Variable", null, Instruction(op, operand: number), stores), $"{op}, stores {stores}");
            }

            foreach (var core in Enum.GetValues<CilOp>())
            {
                long? expected = core == CilOp.Ldarg && !stores ? (2 * number) + 1 : null;
                Assert.AreEqual(expected, (long?)Call(typeof(ProgramFilters), "Variable", null, Instruction(ProgramOp.Core, core, number), stores), $"{core}, stores {stores}");
            }
        }
    }

    // issue 163
    [TestMethod]
    public void OnlyWhatNeverGoesOnToTheNextInstructionEndsABlock()
    {
        ProgramOp[] ends = [ProgramOp.Throw, ProgramOp.Rethrow, ProgramOp.Leave, ProgramOp.Endfinally, ProgramOp.Endfilter];
        foreach (var op in Enum.GetValues<ProgramOp>().Where(o => o != ProgramOp.Core))
        {
            Assert.AreEqual(ends.Contains(op), Call(typeof(ProgramRegions), "EndsBlock", null, Instruction(op)), $"{op}");
        }

        // A ret in a protected block is refused before anyone asks, so it is none of them.
        foreach (var core in Enum.GetValues<CilOp>())
        {
            Assert.AreEqual(core == CilOp.Br, Call(typeof(ProgramRegions), "EndsBlock", null, Instruction(ProgramOp.Core, core)), $"{core}");
        }
    }

    // issue 163
    [TestMethod]
    public void OnlyMembersThatReadNoObjectAreFreeOfOtherThreads()
    {
        ExternalKind[] free = [ExternalKind.ObjectInit, ExternalKind.DelegateNew, ExternalKind.DelegateInvoke, ExternalKind.Opaque, ExternalKind.BigInteger, ExternalKind.Decimal];
        foreach (var kind in Enum.GetValues<ExternalKind>())
        {
            Assert.AreEqual(free.Contains(kind), Call(typeof(ThreadReads), "IsFree", null, kind), $"{kind}");
        }
    }

    /// <summary>A pinned variable is one of an unsafe method. The model has none; the readers of names and types see through the mark.</summary>
    // issue 163
    [TestMethod]
    public void APinnedVariableIsOutsideTheModelAndKeepsItsNameForTheReaders()
    {
        var kinds = Backend.GetTypes().Single(t => t.Name == "KindProvider");
        foreach (var shape in Enum.GetValues<ProgramShape>())
        {
            Assert.AreEqual(ProgramKind.Other, Call(kinds, "GetPinnedType", RuntimeHelpers.GetUninitializedObject(kinds), new ProgramKind(shape, 3, ProgramShape.Int32)), $"{shape}");
        }

        foreach (var (reader, held) in new[] { ("MentionProvider", "Mention"), ("Shapes", "Shape") })
        {
            var provider = Backend.GetTypes().Single(t => t.Name == reader && t.IsNested);
            var value = RuntimeHelpers.GetUninitializedObject(Backend.GetTypes().Single(t => t.Name == held));
            Assert.AreSame(value, Call(provider, "GetPinnedType", RuntimeHelpers.GetUninitializedObject(provider), value), reader);
        }

        var names = typeof(AssemblyInspector).Assembly.GetTypes().Single(t => t.Name == "NameProvider");
        Assert.AreEqual("System.Int32", Call(names, "GetPinnedType", RuntimeHelpers.GetUninitializedObject(names), "System.Int32"));
    }
}
