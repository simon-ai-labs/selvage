using System.Collections.Frozen;

namespace Selvage.Backend.Lean;

/// <summary>The instructions of the profile (ADR-04), as <c>Selvage.Cil.Instr</c> names them.</summary>
public enum CilOp
{
    Nop,
    Ldarg,
    LdcI4,
    LdcI8,
    Dup,
    Pop,
    ConvI8,
    Add,
    Sub,
    Mul,
    AddOvf,
    SubOvf,
    MulOvf,
    And,
    Or,
    Xor,
    Ceq,
    Cgt,
    Clt,
    Br,
    Brfalse,
    Brtrue,
    Beq,
    Bne,
    Bge,
    Bgt,
    Ble,
    Blt,
    Ret,
}

/// <summary>Size of the inline operand of an opcode.</summary>
public enum CilOperand
{
    None,
    Int8,
    UInt8,
    Int32,
    Int64,
    ShortBranch,
    LongBranch,
}

/// <summary>
/// One decoded instruction: its byte offset, the operation, the operand (argument index,
/// constant or absolute branch target) and the offset of the next instruction.
/// </summary>
public sealed record CilInstruction(int Offset, CilOp Op, long Operand, int Next);

/// <summary>A decoded method body: the stack limit from the header and the instructions in order.</summary>
public sealed record CilMethod(int MaxStack, IReadOnlyList<CilInstruction> Code);

/// <summary>Result of decoding: the method, or the reason why the body is outside the profile.</summary>
public sealed record CilDecoding(CilMethod? Method, string? Reason);

/// <summary>
/// Decodes a method body exactly as <c>Selvage.Cil.decode</c> in <c>proofs/Selvage/Cil/Decode.lean</c>
/// does. Its result is not trusted: the generated proof file contains the theorem
/// <c>decode body = some method</c>, which Lean checks. The decoder here serves to write that
/// method down and to reject a body outside the profile before Lean runs.
/// </summary>
public static class CilDecoder
{
    /// <summary>
    /// The opcodes of the profile with the ECMA-335 name, the operation, a fixed operand for the
    /// short forms and the size of the inline operand. Two-byte opcodes start with 0xFE.
    /// </summary>
    public static IReadOnlyList<(int Code, string Name, CilOp Op, long Fixed, CilOperand Operand)> Opcodes { get; } =
    [
        (0x00, "nop", CilOp.Nop, 0, CilOperand.None),
        (0x02, "ldarg.0", CilOp.Ldarg, 0, CilOperand.None),
        (0x03, "ldarg.1", CilOp.Ldarg, 1, CilOperand.None),
        (0x04, "ldarg.2", CilOp.Ldarg, 2, CilOperand.None),
        (0x05, "ldarg.3", CilOp.Ldarg, 3, CilOperand.None),
        (0x0E, "ldarg.s", CilOp.Ldarg, 0, CilOperand.UInt8),
        (0x15, "ldc.i4.m1", CilOp.LdcI4, -1, CilOperand.None),
        (0x16, "ldc.i4.0", CilOp.LdcI4, 0, CilOperand.None),
        (0x17, "ldc.i4.1", CilOp.LdcI4, 1, CilOperand.None),
        (0x18, "ldc.i4.2", CilOp.LdcI4, 2, CilOperand.None),
        (0x19, "ldc.i4.3", CilOp.LdcI4, 3, CilOperand.None),
        (0x1A, "ldc.i4.4", CilOp.LdcI4, 4, CilOperand.None),
        (0x1B, "ldc.i4.5", CilOp.LdcI4, 5, CilOperand.None),
        (0x1C, "ldc.i4.6", CilOp.LdcI4, 6, CilOperand.None),
        (0x1D, "ldc.i4.7", CilOp.LdcI4, 7, CilOperand.None),
        (0x1E, "ldc.i4.8", CilOp.LdcI4, 8, CilOperand.None),
        (0x1F, "ldc.i4.s", CilOp.LdcI4, 0, CilOperand.Int8),
        (0x20, "ldc.i4", CilOp.LdcI4, 0, CilOperand.Int32),
        (0x21, "ldc.i8", CilOp.LdcI8, 0, CilOperand.Int64),
        (0x25, "dup", CilOp.Dup, 0, CilOperand.None),
        (0x26, "pop", CilOp.Pop, 0, CilOperand.None),
        (0x2A, "ret", CilOp.Ret, 0, CilOperand.None),
        (0x2B, "br.s", CilOp.Br, 0, CilOperand.ShortBranch),
        (0x2C, "brfalse.s", CilOp.Brfalse, 0, CilOperand.ShortBranch),
        (0x2D, "brtrue.s", CilOp.Brtrue, 0, CilOperand.ShortBranch),
        (0x2E, "beq.s", CilOp.Beq, 0, CilOperand.ShortBranch),
        (0x2F, "bge.s", CilOp.Bge, 0, CilOperand.ShortBranch),
        (0x30, "bgt.s", CilOp.Bgt, 0, CilOperand.ShortBranch),
        (0x31, "ble.s", CilOp.Ble, 0, CilOperand.ShortBranch),
        (0x32, "blt.s", CilOp.Blt, 0, CilOperand.ShortBranch),
        (0x33, "bne.un.s", CilOp.Bne, 0, CilOperand.ShortBranch),
        (0x38, "br", CilOp.Br, 0, CilOperand.LongBranch),
        (0x39, "brfalse", CilOp.Brfalse, 0, CilOperand.LongBranch),
        (0x3A, "brtrue", CilOp.Brtrue, 0, CilOperand.LongBranch),
        (0x3B, "beq", CilOp.Beq, 0, CilOperand.LongBranch),
        (0x3C, "bge", CilOp.Bge, 0, CilOperand.LongBranch),
        (0x3D, "bgt", CilOp.Bgt, 0, CilOperand.LongBranch),
        (0x3E, "ble", CilOp.Ble, 0, CilOperand.LongBranch),
        (0x3F, "blt", CilOp.Blt, 0, CilOperand.LongBranch),
        (0x40, "bne.un", CilOp.Bne, 0, CilOperand.LongBranch),
        (0x58, "add", CilOp.Add, 0, CilOperand.None),
        (0x59, "sub", CilOp.Sub, 0, CilOperand.None),
        (0x5A, "mul", CilOp.Mul, 0, CilOperand.None),
        (0x5F, "and", CilOp.And, 0, CilOperand.None),
        (0x60, "or", CilOp.Or, 0, CilOperand.None),
        (0x61, "xor", CilOp.Xor, 0, CilOperand.None),
        (0x6A, "conv.i8", CilOp.ConvI8, 0, CilOperand.None),
        (0xD6, "add.ovf", CilOp.AddOvf, 0, CilOperand.None),
        (0xD8, "mul.ovf", CilOp.MulOvf, 0, CilOperand.None),
        (0xDA, "sub.ovf", CilOp.SubOvf, 0, CilOperand.None),
        (0xFE01, "ceq", CilOp.Ceq, 0, CilOperand.None),
        (0xFE02, "cgt", CilOp.Cgt, 0, CilOperand.None),
        (0xFE04, "clt", CilOp.Clt, 0, CilOperand.None),
    ];

    private static readonly FrozenDictionary<int, (int Code, string Name, CilOp Op, long Fixed, CilOperand Operand)> ByCode =
        Opcodes.ToFrozenDictionary(o => o.Code);

    /// <summary>Decodes header and IL; see the Lean definition for the rules.</summary>
    public static CilDecoding Decode(ReadOnlySpan<byte> body)
    {
        if (body.IsEmpty)
        {
            return new CilDecoding(null, "The method body is empty.");
        }

        var header = body[0];
        if ((header & 3) == 2)
        {
            var size = header >> 2;
            return body.Length - 1 == size
                ? DecodeCode(body[1..], 8)
                : new CilDecoding(null, $"The tiny header names {size} bytes of code, the body has {body.Length - 1}.");
        }

        if ((header & 3) != 3)
        {
            return new CilDecoding(null, "The method header is neither tiny nor fat.");
        }

        if (body.Length < 12)
        {
            return new CilDecoding(null, "The fat method header is incomplete.");
        }

        var flags = header | ((body[1] & 0x0F) << 8);
        if (body[1] >> 4 != 3)
        {
            return new CilDecoding(null, "The fat method header does not have the size of three words.");
        }

        if ((flags & 0x0C) != 0)
        {
            return new CilDecoding(null, "The method has further sections (exception handlers); they are outside the profile.");
        }

        var maxStack = body[2] | (body[3] << 8);
        var codeSize = ReadUInt32(body[4..8]);
        if (ReadUInt32(body[8..12]) != 0)
        {
            return new CilDecoding(null, "The method has local variables; they are outside the profile.");
        }

        return codeSize == (uint)(body.Length - 12)
            ? DecodeCode(body[12..], maxStack)
            : new CilDecoding(null, $"The fat header names {codeSize} bytes of code, the body has {body.Length - 12}.");
    }

    private static CilDecoding DecodeCode(ReadOnlySpan<byte> il, int maxStack)
    {
        var code = new List<CilInstruction>();
        var offset = 0;
        while (offset < il.Length)
        {
            var value = il[offset] == 0xFE && offset + 1 < il.Length ? 0xFE00 | il[offset + 1] : il[offset];
            if (!ByCode.TryGetValue(value, out var entry))
            {
                return new CilDecoding(null, $"The opcode 0x{value:X2} at IL offset {offset} is outside the profile.");
            }

            var start = offset + (value > 0xFF ? 2 : 1);
            var width = entry.Operand switch
            {
                CilOperand.None => 0,
                CilOperand.Int8 or CilOperand.UInt8 or CilOperand.ShortBranch => 1,
                CilOperand.Int32 or CilOperand.LongBranch => 4,
                _ => 8,
            };
            if (start + width > il.Length)
            {
                return new CilDecoding(null, $"The operand of '{entry.Name}' at IL offset {offset} is cut off.");
            }

            var next = start + width;
            var operand = il.Slice(start, width);
            long argument = entry.Operand switch
            {
                CilOperand.None => entry.Fixed,
                CilOperand.UInt8 => operand[0],
                CilOperand.Int8 => (sbyte)operand[0],
                CilOperand.Int32 => (int)ReadUInt32(operand),
                CilOperand.Int64 => (long)(ReadUInt32(operand[..4]) | ((ulong)ReadUInt32(operand[4..]) << 32)),
                CilOperand.ShortBranch => next + (sbyte)operand[0],
                _ => next + (long)(int)ReadUInt32(operand),
            };
            if (entry.Operand is CilOperand.ShortBranch or CilOperand.LongBranch && argument < 0)
            {
                return new CilDecoding(null, $"The branch at IL offset {offset} jumps before the start of the method.");
            }

            code.Add(new CilInstruction(offset, entry.Op, argument, next));
            offset = next;
        }

        return new CilDecoding(new CilMethod(maxStack, code), null);
    }

    private static uint ReadUInt32(ReadOnlySpan<byte> b) => (uint)(b[0] | (b[1] << 8) | (b[2] << 16) | (b[3] << 24));
}
