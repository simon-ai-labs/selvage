namespace Selvage.Backend.Lean;

/// <summary>
/// The body of a method in place of a member of .NET. What its IL says about .NET is trusted (assumptions A20 and A38); it stands where the member is described, and only the frame around it is made here.
/// Lean decodes the bytes again, as those of every other method.
/// </summary>
public static class DescribedCode
{
    /// <summary>The body with its header (ECMA-335 II.25.4) and the decoded instructions. Code from 64 bytes on does not fit behind the short header.</summary>
    /// <param name="method">The name for the message if the IL is wrong. That is an error of this program and never one of the user.</param>
    /// <param name="il">The instructions without a header.</param>
    /// <param name="locals">The token for the signature of the local variables, which start with zeros; 0 if there are none.</param>
    public static (byte[] Body, ProgramCode Code) Of(string method, byte[] il, int locals = 0)
    {
        ArgumentNullException.ThrowIfNull(il);
        byte[] body = il.Length < 64 && locals == 0 ? [(byte)(il.Length << 2 | 2), .. il] : [0x13, 0x30, 8, 0, .. Bytes(il.Length), .. Bytes(locals), .. il];
        var (code, reason) = ProgramDecoder.Decode(body, locals != 0);
        return (body, code ?? throw new InvalidOperationException($"The described method {method} cannot be decoded. {reason}"));
    }

    /// <summary>A token or a number of 32 bits as an operand. A character gets four bytes as well, which <see cref="BitConverter"/> would not give it.</summary>
    internal static byte[] Bytes(int operand) => BitConverter.GetBytes(operand);
}
