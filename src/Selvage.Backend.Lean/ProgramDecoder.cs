namespace Selvage.Backend.Lean;

/// <summary>
/// Decodes a method body as <c>Selvage.Program.decode</c> in <c>proofs/Selvage/Program/Decode.lean</c> does.
/// The result is not trusted: Lean decodes the same bytes itself. The decoder here finds the metadata tokens
/// to follow and names the reason when a body lies outside the profile.
/// </summary>
public static class ProgramDecoder
{
    /// <summary>The opcodes beyond <see cref="CilDecoder.Opcodes"/>, with ECMA-335 name and size of the operand; a token is an <c>Int32</c>.</summary>
    public static IReadOnlyList<(int Code, string Name, ProgramOp Op, long Fixed, CilOperand Operand)> Opcodes { get; } =
    [
        (0x06, "ldloc.0", ProgramOp.Ldloc, 0, CilOperand.None),
        (0x07, "ldloc.1", ProgramOp.Ldloc, 1, CilOperand.None),
        (0x08, "ldloc.2", ProgramOp.Ldloc, 2, CilOperand.None),
        (0x09, "ldloc.3", ProgramOp.Ldloc, 3, CilOperand.None),
        (0x0A, "stloc.0", ProgramOp.Stloc, 0, CilOperand.None),
        (0x0B, "stloc.1", ProgramOp.Stloc, 1, CilOperand.None),
        (0x0C, "stloc.2", ProgramOp.Stloc, 2, CilOperand.None),
        (0x0D, "stloc.3", ProgramOp.Stloc, 3, CilOperand.None),
        (0x0F, "ldarga.s", ProgramOp.Ldarga, 0, CilOperand.UInt8),
        (0x10, "starg.s", ProgramOp.Starg, 0, CilOperand.UInt8),
        (0x11, "ldloc.s", ProgramOp.Ldloc, 0, CilOperand.UInt8),
        (0x12, "ldloca.s", ProgramOp.Ldloca, 0, CilOperand.UInt8),
        (0x13, "stloc.s", ProgramOp.Stloc, 0, CilOperand.UInt8),
        (0x14, "ldnull", ProgramOp.Ldnull, 0, CilOperand.None),
        (0x22, "ldc.r4", ProgramOp.LdcR4, 0, CilOperand.Int32),
        (0x23, "ldc.r8", ProgramOp.LdcR8, 0, CilOperand.Int64),
        (0x28, "call", ProgramOp.Call, 0, CilOperand.Int32),
        (0x34, "bge.un.s", ProgramOp.BgeUn, 0, CilOperand.ShortBranch),
        (0x35, "bgt.un.s", ProgramOp.BgtUn, 0, CilOperand.ShortBranch),
        (0x36, "ble.un.s", ProgramOp.BleUn, 0, CilOperand.ShortBranch),
        (0x37, "blt.un.s", ProgramOp.BltUn, 0, CilOperand.ShortBranch),
        (0x41, "bge.un", ProgramOp.BgeUn, 0, CilOperand.LongBranch),
        (0x42, "bgt.un", ProgramOp.BgtUn, 0, CilOperand.LongBranch),
        (0x43, "ble.un", ProgramOp.BleUn, 0, CilOperand.LongBranch),
        (0x44, "blt.un", ProgramOp.BltUn, 0, CilOperand.LongBranch),
        (0x45, "switch", ProgramOp.Switch, 0, CilOperand.Int32),
        (0x5B, "div", ProgramOp.Num, 0, CilOperand.None),
        (0x5C, "div.un", ProgramOp.Num, 0, CilOperand.None),
        (0x5D, "rem", ProgramOp.Num, 0, CilOperand.None),
        (0x5E, "rem.un", ProgramOp.Num, 0, CilOperand.None),
        (0x62, "shl", ProgramOp.Shift, 0, CilOperand.None),
        (0x63, "shr", ProgramOp.Shift, 0, CilOperand.None),
        (0x64, "shr.un", ProgramOp.Shift, 0, CilOperand.None),
        (0x65, "neg", ProgramOp.Neg, 0, CilOperand.None),
        (0x66, "not", ProgramOp.Not, 0, CilOperand.None),
        (0x67, "conv.i1", ProgramOp.Conv, 0, CilOperand.None),
        (0x68, "conv.i2", ProgramOp.Conv, 0, CilOperand.None),
        (0x69, "conv.i4", ProgramOp.ConvI4, 0, CilOperand.None),
        (0x6D, "conv.u4", ProgramOp.Conv, 0, CilOperand.None),
        (0x6E, "conv.u8", ProgramOp.Conv, 1, CilOperand.None),
        (0x6F, "callvirt", ProgramOp.Callvirt, 0, CilOperand.Int32),
        (0x72, "ldstr", ProgramOp.Ldstr, 0, CilOperand.Int32),
        (0x73, "newobj", ProgramOp.Newobj, 0, CilOperand.Int32),
        (0x74, "castclass", ProgramOp.Castclass, 0, CilOperand.Int32),
        (0x75, "isinst", ProgramOp.Isinst, 0, CilOperand.Int32),
        (0x7A, "throw", ProgramOp.Throw, 0, CilOperand.None),
        (0x7B, "ldfld", ProgramOp.Ldfld, 0, CilOperand.Int32),
        (0x7C, "ldflda", ProgramOp.Ldflda, 0, CilOperand.Int32),
        (0x7D, "stfld", ProgramOp.Stfld, 0, CilOperand.Int32),
        (0x7E, "ldsfld", ProgramOp.Ldsfld, 0, CilOperand.Int32),
        (0x80, "stsfld", ProgramOp.Stsfld, 0, CilOperand.Int32),
        (0x82, "conv.ovf.i1.un", ProgramOp.ConvOvf, 0, CilOperand.None),
        (0x83, "conv.ovf.i2.un", ProgramOp.ConvOvf, 0, CilOperand.None),
        (0x84, "conv.ovf.i4.un", ProgramOp.ConvOvf, 0, CilOperand.None),
        (0x85, "conv.ovf.i8.un", ProgramOp.ConvOvf, 1, CilOperand.None),
        (0x86, "conv.ovf.u1.un", ProgramOp.ConvOvf, 0, CilOperand.None),
        (0x87, "conv.ovf.u2.un", ProgramOp.ConvOvf, 0, CilOperand.None),
        (0x88, "conv.ovf.u4.un", ProgramOp.ConvOvf, 0, CilOperand.None),
        (0x89, "conv.ovf.u8.un", ProgramOp.ConvOvf, 1, CilOperand.None),
        (0x8D, "newarr", ProgramOp.Newarr, 0, CilOperand.Int32),
        (0x8E, "ldlen", ProgramOp.Ldlen, 0, CilOperand.None),
        (0x90, "ldelem.i1", ProgramOp.Ldelem, 0, CilOperand.None),
        (0x91, "ldelem.u1", ProgramOp.Ldelem, 0, CilOperand.None),
        (0x92, "ldelem.i2", ProgramOp.Ldelem, 0, CilOperand.None),
        (0x93, "ldelem.u2", ProgramOp.Ldelem, 0, CilOperand.None),
        (0x94, "ldelem.i4", ProgramOp.LdelemI4, 0, CilOperand.None),
        (0x95, "ldelem.u4", ProgramOp.Ldelem, 0, CilOperand.None),
        (0x96, "ldelem.i8", ProgramOp.LdelemI8, 0, CilOperand.None),
        (0x9A, "ldelem.ref", ProgramOp.LdelemRef, 0, CilOperand.None),
        (0x9C, "stelem.i1", ProgramOp.Stelem, 0, CilOperand.None),
        (0x9D, "stelem.i2", ProgramOp.Stelem, 0, CilOperand.None),
        (0x9E, "stelem.i4", ProgramOp.Stelem, 0, CilOperand.None),
        (0x9F, "stelem.i8", ProgramOp.Stelem, 1, CilOperand.None),
        (0xA2, "stelem.ref", ProgramOp.StelemRef, 0, CilOperand.None),
        (0xB3, "conv.ovf.i1", ProgramOp.ConvOvf, 0, CilOperand.None),
        (0xB4, "conv.ovf.u1", ProgramOp.ConvOvf, 0, CilOperand.None),
        (0xB5, "conv.ovf.i2", ProgramOp.ConvOvf, 0, CilOperand.None),
        (0xB6, "conv.ovf.u2", ProgramOp.ConvOvf, 0, CilOperand.None),
        (0xB7, "conv.ovf.i4", ProgramOp.ConvOvf, 0, CilOperand.None),
        (0xB8, "conv.ovf.u4", ProgramOp.ConvOvf, 0, CilOperand.None),
        (0xB9, "conv.ovf.i8", ProgramOp.ConvOvf, 1, CilOperand.None),
        (0xBA, "conv.ovf.u8", ProgramOp.ConvOvf, 1, CilOperand.None),
        (0xD1, "conv.u2", ProgramOp.Conv, 0, CilOperand.None),
        (0xD2, "conv.u1", ProgramOp.Conv, 0, CilOperand.None),
        (0xD7, "add.ovf.un", ProgramOp.NumOvf, 0, CilOperand.None),
        (0xD9, "mul.ovf.un", ProgramOp.NumOvf, 0, CilOperand.None),
        (0xDB, "sub.ovf.un", ProgramOp.NumOvf, 0, CilOperand.None),
        (0xDC, "endfinally", ProgramOp.Endfinally, 0, CilOperand.None),
        (0xDD, "leave", ProgramOp.Leave, 0, CilOperand.LongBranch),
        (0xDE, "leave.s", ProgramOp.Leave, 0, CilOperand.ShortBranch),
        (0xFE03, "cgt.un", ProgramOp.CgtUn, 0, CilOperand.None),
        (0xFE05, "clt.un", ProgramOp.CltUn, 0, CilOperand.None),
        (0xFE06, "ldftn", ProgramOp.Ldftn, 0, CilOperand.Int32),
        (0xFE11, "endfilter", ProgramOp.Endfilter, 0, CilOperand.None),
        (0xFE1A, "rethrow", ProgramOp.Rethrow, 0, CilOperand.None),
        (0xFE15, "initobj", ProgramOp.Initobj, 0, CilOperand.Int32),
        (0xFE16, "constrained.", ProgramOp.Constrained, 0, CilOperand.Int32),
    ];

    private sealed record Entry(string Name, ProgramOp Op, CilOp Core, long Fixed, CilOperand Operand);

    private static readonly FrozenDictionary<int, Entry> ByCode =
        CilDecoder.Opcodes.Select(o => (o.Code, Entry: new Entry(o.Name, ProgramOp.Core, o.Op, o.Fixed, o.Operand)))
            .Concat(Opcodes.Select(o => (o.Code, Entry: new Entry(o.Name, o.Op, default, o.Fixed, o.Operand))))
            .ToFrozenDictionary(o => o.Code, o => o.Entry);

    /// <summary>The token of the signature that describes the local variables; 0 if there are none or the header does not name one.</summary>
    public static int LocalsToken(ReadOnlySpan<byte> body)
        => body.Length >= MethodFormat.FatHeader && MethodFormat.IsFat(body[0]) ? BinaryPrimitives.ReadInt32LittleEndian(body[8..12]) : 0;

    /// <summary>What an instruction for arrays means to the reader (ADR-29).</summary>
    [Verify]
    private static string Arrays(int opcode)
    {
        Spec.Ensures((string r) => (r != "") == (opcode == 0x8F || opcode == 0xA3 || opcode == 0xA4 || opcode == 0xD0));

        return opcode switch
        {
            0x8F => " It takes the address of an entry of an array, as x[i]++ and x[i].F = … do.",
            0xA3 or 0xA4 => " It reads or stores an entry of an array whose type is a struct.",
            0xD0 => " It stands for typeof or for a new array with three or more constants other than 0, false and null.",
            _ => "",
        };
    }

    /// <summary>Decodes header and IL, or says why the body lies outside the profile.</summary>
    /// <param name="hasLocals">Whether the signature of the local variables names any.</param>
    public static ReadCode Decode(ReadOnlySpan<byte> body, bool hasLocals)
    {
        if (body.IsEmpty)
        {
            return new(null, "The method body is empty.");
        }

        if (MethodFormat.IsTiny(body[0]))
        {
            return body.Length - 1 == MethodFormat.TinyCode(body[0])
                ? DecodeCode(body[1..], 8)
                : new(null, $"The tiny header names {Text(MethodFormat.TinyCode(body[0]))} bytes of code, the body has {Text(body.Length - 1)}.");
        }

        if (!MethodFormat.IsFat(body[0]) || body.Length < MethodFormat.FatHeader || MethodFormat.HeaderSize(body[1]) != MethodFormat.FatHeader)
        {
            return new(null, "The method header is neither tiny nor a fat one of three words.");
        }

        if ((body[0] & 4) != 0)
        {
            return new(null, "The method header has a flag that ECMA-335 does not know.");
        }

        if (hasLocals && !MethodFormat.InitializesLocals(body[0]))
        {
            return new(null, "The method does not initialize its local variables (SkipLocalsInit); that is outside the profile.");
        }

        var size = BinaryPrimitives.ReadUInt32LittleEndian(body[4..8]);
        if (MethodFormat.HasSections(body[0]) && size <= (uint)(body.Length - 12))
        {
            var read = DecodeCode(body.Slice(12, (int)size), BinaryPrimitives.ReadUInt16LittleEndian(body[2..4]));
            if (read.Code is not { } code)
            {
                return read;
            }

            var behind = body[(12 + (int)size)..];
            var (regions, problem) = behind.Length < ProgramRegions.Padding((int)size) ? (null, "The table of exception handlers is cut off.") : ProgramRegions.Read(behind[ProgramRegions.Padding((int)size)..]);
            return regions is null ? new(null, problem) : new(code with { Regions = regions }, null);
        }

        return size == (uint)(body.Length - 12)
            ? DecodeCode(body[12..], BinaryPrimitives.ReadUInt16LittleEndian(body[2..4]))
            : new(null, $"The fat header names {size.ToString(CultureInfo.InvariantCulture)} bytes of code, the body has {Text(body.Length - 12)}.");
    }

    /// <summary>The opcode at this place. One that starts with 0xFE has two bytes.</summary>
    internal static int Opcode(ReadOnlySpan<byte> il, int offset) => il[offset] == 0xFE && offset + 1 < il.Length ? 0xFE00 | il[offset + 1] : il[offset];

    private static ReadCode DecodeCode(ReadOnlySpan<byte> il, int maxStack)
    {
        var code = new List<ProgramInstruction>();
        var offset = 0;
        while (offset < il.Length)
        {
            var value = Opcode(il, offset);
            if (!ByCode.TryGetValue(value, out var entry))
            {
                return new(null, $"The opcode 0x{value.ToString("X2", CultureInfo.InvariantCulture)} at IL offset {Text(offset)} is outside the profile.{Arrays(value)}") { Offset = offset, Opcode = value };
            }

            var start = offset + MethodFormat.OpcodeSize(value);
            long width = MethodFormat.Width(entry.Operand);
            var isSwitch = entry.Op == ProgramOp.Switch;
            if (isSwitch && start + 4 <= il.Length)
            {
                width += 4L * BinaryPrimitives.ReadUInt32LittleEndian(il[start..]);
            }

            if (start + width > il.Length)
            {
                return new(null, $"The operand of '{entry.Name}' at IL offset {Text(offset)} is cut off.") { Offset = offset };
            }

            var next = start + (int)width;
            var operand = il[start..next];
            var targets = new List<int>();
            for (var at = 4; isSwitch && at < operand.Length; at += 4)
            {
                targets.Add(next + BinaryPrimitives.ReadInt32LittleEndian(operand[at..]));
            }

            long argument = entry.Operand switch
            {
                CilOperand.None => entry.Fixed,
                CilOperand.UInt8 => operand[0],
                CilOperand.Int8 => (sbyte)operand[0],
                CilOperand.Int32 when entry.Op == ProgramOp.LdcR4 => BinaryPrimitives.ReadUInt32LittleEndian(operand),
                CilOperand.Int32 => isSwitch ? 0 : BinaryPrimitives.ReadInt32LittleEndian(operand),
                CilOperand.Int64 => BinaryPrimitives.ReadInt64LittleEndian(operand),
                CilOperand.ShortBranch => next + (sbyte)operand[0],
                _ => next + (long)BinaryPrimitives.ReadInt32LittleEndian(operand),
            };
            if (MethodFormat.JumpsOut(entry.Operand, argument) || targets.Exists(t => t < 0))
            {
                return new(null, $"The branch at IL offset {Text(offset)} jumps before the start of the method.") { Offset = offset };
            }

            code.Add(new ProgramInstruction(offset, entry.Op, entry.Core, argument, targets, next));
            offset = next;
        }

        return new(new ProgramCode(maxStack, code), null);
    }

    private static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);
}
