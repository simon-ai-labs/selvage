using System.Collections.Frozen;
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;

namespace Selvage.Backend.Lean;

/// <summary>An instruction of any body: opcode, token or other 32-bit operand, and the offsets it can jump to.</summary>
internal readonly record struct IlInstruction(int Offset, ILOpCode Op, int Operand, IReadOnlyList<int> Targets);

/// <summary>
/// Walks over the instructions of an arbitrary method, also outside the profile. It answers only which
/// instruction names a token; what the instructions mean is not its business.
/// </summary>
internal static class IlReader
{
    private static readonly FrozenDictionary<int, OpCode> Opcodes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(f => (OpCode)f.GetValue(null)!).ToFrozenDictionary(o => (int)(ushort)o.Value);

    public static List<IlInstruction> Read(BlobReader il)
    {
        var code = new List<IlInstruction>();
        while (il.RemainingBytes > 0)
        {
            var offset = il.Offset;
            int value = il.ReadByte();
            value = value == 0xFE ? 0xFE00 | il.ReadByte() : value;
            var opcode = Opcodes.TryGetValue(value, out var known) ? known : throw new BadImageFormatException($"Unknown opcode 0x{value:X2}.");
            var operand = 0;
            List<int> targets = [];
            switch (opcode.OperandType)
            {
                case OperandType.InlineNone:
                    break;
                case OperandType.ShortInlineBrTarget:
                    operand = il.ReadSByte();
                    targets.Add(il.Offset + operand);
                    break;
                case OperandType.InlineBrTarget:
                    operand = il.ReadInt32();
                    targets.Add(il.Offset + operand);
                    break;
                case OperandType.ShortInlineI or OperandType.ShortInlineVar:
                    operand = il.ReadByte();
                    break;
                case OperandType.InlineVar:
                    operand = il.ReadUInt16();
                    break;
                case OperandType.InlineI8 or OperandType.InlineR:
                    il.ReadInt64();
                    break;
                case OperandType.InlineSwitch:
                    var count = il.ReadUInt32();
                    for (var i = 0u; i < count; i++)
                    {
                        targets.Add(il.ReadInt32());
                    }

                    targets = targets.ConvertAll(t => il.Offset + t);
                    break;
                default:
                    operand = il.ReadInt32();
                    break;
            }

            code.Add(new IlInstruction(offset, (ILOpCode)value, operand, targets));
        }

        return code;
    }
}
