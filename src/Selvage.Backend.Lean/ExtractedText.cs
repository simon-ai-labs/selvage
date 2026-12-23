using System.Globalization;
using System.Text;

namespace Selvage.Backend.Lean;

/// <summary>
/// Writes the extracted method as a Lean section <c>Extracted</c>: origin, the raw body bytes, the
/// decoded method and the theorem that Lean's decoder yields exactly this method from the bytes.
/// The section is part of the generated proof file; nothing in it is trusted without Lean's check
/// except the bytes themselves.
/// </summary>
public static class ExtractedText
{
    public static string Section(CilExtraction extraction, string signature)
    {
        ArgumentNullException.ThrowIfNull(extraction);
        var method = extraction.Decoding.Method
            ?? throw new ArgumentException("Only a body inside the profile can be written: " + extraction.Decoding.Reason, nameof(extraction));
        var sb = new StringBuilder();
        sb.Append("namespace Extracted\n\n");
        sb.Append("/-- SHA-256 of the assembly the body was read from. -/\n");
        sb.Append("def assemblySha256 : String := \"").Append(extraction.AssemblySha256).Append("\"\n");
        sb.Append("/-- The method in the assembly, as the inspector names it. -/\n");
        sb.Append("def signature : String := ").Append(Quote(signature)).Append('\n');
        sb.Append("/-- Header and IL of the method body (token 0x")
            .Append(extraction.MethodToken.ToString("X8", CultureInfo.InvariantCulture)).Append("), unchanged. -/\n");
        sb.Append("def body : List Nat := [")
            .Append(string.Join(", ", extraction.Body.Select(b => "0x" + b.ToString("X2", CultureInfo.InvariantCulture)))).Append("]\n\n");
        sb.Append("def method : Selvage.Cil.Method where\n");
        sb.Append("  maxStack := ").Append(method.MaxStack.ToString(CultureInfo.InvariantCulture)).Append('\n');
        sb.Append("  code := [");
        sb.Append(string.Join(",\n    ", method.Code.Select(i =>
            $"({i.Offset.ToString(CultureInfo.InvariantCulture)}, {Instruction(i)}, {i.Next.ToString(CultureInfo.InvariantCulture)})")));
        sb.Append("]\n\n");
        sb.Append("/-- Fuel for one run: each instruction at most once, as long as no branch goes backwards. -/\n");
        sb.Append("def bound : Nat := ").Append(method.Code.Count.ToString(CultureInfo.InvariantCulture)).Append("\n\n");
        sb.Append("theorem decoded : Selvage.Cil.decode body = some method := by decide +kernel\n\n");
        sb.Append("end Extracted\n");
        return sb.ToString();
    }

    public static string Instruction(CilInstruction i)
    {
        ArgumentNullException.ThrowIfNull(i);
        var operand = i.Operand.ToString(CultureInfo.InvariantCulture);
        return i.Op switch
        {
            CilOp.Nop => ".nop",
            CilOp.Ldarg => ".ldarg " + operand,
            CilOp.LdcI4 => ".ldcI4 " + Constant(i.Operand, 32),
            CilOp.LdcI8 => ".ldcI8 " + Constant(i.Operand, 64),
            CilOp.Dup => ".dup",
            CilOp.Pop => ".pop",
            CilOp.ConvI8 => ".convI8",
            CilOp.Add => ".binop .add",
            CilOp.Sub => ".binop .sub",
            CilOp.Mul => ".binop .mul",
            CilOp.AddOvf => ".binop .addOvf",
            CilOp.SubOvf => ".binop .subOvf",
            CilOp.MulOvf => ".binop .mulOvf",
            CilOp.And => ".binop .and",
            CilOp.Or => ".binop .or",
            CilOp.Xor => ".binop .xor",
            CilOp.Ceq => ".binop .ceq",
            CilOp.Cgt => ".binop .cgt",
            CilOp.Clt => ".binop .clt",
            CilOp.Br => ".br " + operand,
            CilOp.Brfalse => ".brfalse " + operand,
            CilOp.Brtrue => ".brtrue " + operand,
            CilOp.Beq => ".bcmp .eq " + operand,
            CilOp.Bne => ".bcmp .ne " + operand,
            CilOp.Bge => ".bcmp .ge " + operand,
            CilOp.Bgt => ".bcmp .gt " + operand,
            CilOp.Ble => ".bcmp .le " + operand,
            CilOp.Blt => ".bcmp .lt " + operand,
            _ => ".ret",
        };
    }

    /// <summary>A literal of the given width; negative values as <c>BitVec.ofInt</c>, so that the text stays readable.</summary>
    private static string Constant(long value, int width)
        => value >= 0
            ? "(" + value.ToString(CultureInfo.InvariantCulture) + " : BitVec " + width.ToString(CultureInfo.InvariantCulture) + ")"
            : "(BitVec.ofInt " + width.ToString(CultureInfo.InvariantCulture) + " (" + value.ToString(CultureInfo.InvariantCulture) + "))";

    internal static string Quote(string text)
    {
        var sb = new StringBuilder("\"");
        foreach (var c in text)
        {
            sb.Append(c switch
            {
                '"' => "\\\"",
                '\\' => "\\\\",
                '\n' => "\\n",
                _ => c.ToString(),
            });
        }

        return sb.Append('"').ToString();
    }
}
