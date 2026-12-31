using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace Selvage.Cli.Pipeline;

/// <summary>
/// The search runs the IL of a DLL on the machine that builds it, also if the header names another architecture (ADR-39). Evidence and proof
/// are about the file; an adapted image exists only in the memory of the child process.
/// </summary>
public static class ProbeImage
{
    /// <summary>What the runtime says of a file for another architecture (<c>CLR_E_BIND_ARCHITECTURE_MISMATCH</c>).</summary>
    private const int WrongArchitecture = unchecked((int)0x80132006);

    /// <summary>
    /// The image as this process can load it, or null if the file itself is to be loaded. Only the field Machine of the header differs
    /// (ECMA-335 II.25.2.2). Adapted is an image with nothing but IL, and only between x64 and arm64: both have 64 bits and the same layout of the file.
    /// </summary>
    public static byte[]? Adapted(byte[] image, Architecture process)
    {
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var headers = pe.PEHeaders;
        var built = headers.CoffHeader.Machine;
        var own = Own(process);
        if (own == Machine.Unknown || built is not (Machine.Amd64 or Machine.Arm64) || built == own
            || headers.CorHeader is null || headers.PEHeader!.Magic != PEMagic.PE32Plus || AssemblyInspector.HasNativeCode(pe))
        {
            return null;
        }

        var adapted = (byte[])image.Clone();
        BinaryPrimitives.WriteUInt16LittleEndian(adapted.AsSpan(headers.CoffHeaderStartOffset), (ushort)own);
        return adapted;
    }

    /// <summary>What the result says of a search that ran an adapted image; null if it ran the file.</summary>
    public static string? Note(string file, byte[] image, Architecture process)
        => Adapted(image, process) is null ? null : $"The search ran the IL of {file} on {Name(process)}; the DLL is built for {Built(image)}.";

    /// <summary>
    /// Whether the runtime refused the assembly only because of the machine it runs on. It has a name for that, but calls an architecture it does not know
    /// a bad image, also that of a ReadyToRun image, which writes the operating system into the same field.
    /// </summary>
    internal static bool IsForeign(Exception refused, byte[] image, Architecture process)
    {
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var built = pe.PEHeaders.CoffHeader.Machine;
        return refused.HResult == WrongArchitecture || (pe.PEHeaders.CorHeader is not null && built != Machine.I386 && built != Own(process));
    }

    /// <summary>Why the runtime refused the file, and the way out. <c>PlatformTarget</c> decides about the IL of a project, not about native code.</summary>
    public static string Refusal(string file, byte[] image, Architecture process)
        => $"{file} is built for {Built(image)} and cannot be run in this process ({Name(process)}), so no counterexample can be searched. "
            + (IsNative(image)
                ? "It contains native code, as a ReadyToRun DLL does: the search needs its build without native code, or the one for this platform, for example with the RuntimeIdentifier of this machine."
                : "Set <PlatformTarget>AnyCPU</PlatformTarget> in its project.");

    private static bool IsNative(byte[] image)
    {
        using var read = new AssemblyImage(image);
        return AssemblyInspector.HasNativeCode(read);
    }

    private static Machine Own(Architecture process) => process switch
    {
        Architecture.X64 => Machine.Amd64,
        Architecture.Arm64 => Machine.Arm64,
        _ => Machine.Unknown,
    };

    private static string Name(Architecture process) => process.ToString().ToLowerInvariant();

    /// <summary>The architecture in the header, as <c>PlatformTarget</c> names it.</summary>
    private static string Built(byte[] image)
    {
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        return pe.PEHeaders.CoffHeader.Machine switch
        {
            Machine.I386 => "x86",
            Machine.Amd64 => "x64",
            Machine.Arm64 => "arm64",
            Machine.Arm or Machine.ArmThumb2 => "arm",
            _ => "another platform",
        };
    }
}
