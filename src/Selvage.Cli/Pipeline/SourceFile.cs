using System.Text.Unicode;
using Microsoft.CodeAnalysis.Text;

namespace Selvage.Cli.Pipeline;

/// <summary>
/// A source file and how the compiler read it (EncodedStringText in Roslyn): a byte order mark decides, otherwise the code page of the
/// project, otherwise UTF-8, and for a file that is not UTF-8 the code page of the system the compiler runs on. The text of a source
/// generator it does not read at all: it has the text in memory and writes the file in an encoding the generator chose.
/// </summary>
/// <param name="Path">The file.</param>
/// <param name="Bytes">Its content.</param>
/// <param name="Generated">Whether the compiler wrote it for a source generator.</param>
public sealed record SourceFile(string Path, byte[] Bytes, bool Generated)
{
    /// <summary>U+FFFD, which an encoding also writes for half of a surrogate pair.</summary>
    private const char Replacement = '\uFFFD';

    /// <summary>The code page of this system, asked for as the compiler does it: on Windows the one for programs without Unicode, elsewhere UTF-8.</summary>
    public static Encoding SystemCodePage()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(0);
    }

    /// <summary>The text, if the compiler ran with this code page of the project (null if it names none) on a system with the other one.</summary>
    public SourceText Text(Encoding? codePage, Encoding system, SourceHashAlgorithm checksum)
        => SourceText.From(Bytes, Bytes.Length, Generated || codePage is null && IsUnicode(Bytes) ? Encoding.UTF8 : codePage ?? system, checksum);

    /// <summary>Whether the bytes have one reading without any code page: they start with a byte order mark or are UTF-8.</summary>
    public static bool IsUnicode(byte[] bytes) => HasMark(bytes) || Utf8.IsValid(bytes);

    /// <summary>Why the text the compiler had is not known from the file, or null if it is.</summary>
    /// <param name="codePage">The code page the project names, or null.</param>
    /// <param name="sameSystem">Whether the compiler ran on this system.</param>
    public string? Unknown(Encoding? codePage, bool sameSystem)
        => Generated ? UnknownGenerated()
            : codePage is not null || sameSystem || IsUnicode(Bytes) ? null
            : $"'{Path}' is not UTF-8 ({FirstOutsideUtf8()}), and the project states no CodePage. The compiler then reads it in the code page of its system, "
                + "and which one that was for this DLL is not known. Save the file as UTF-8 or set CodePage.";

    /// <summary>
    /// A generator can choose an encoding that cannot write all of its text. ASCII writes a question mark for a paragraph sign and Latin-1 the
    /// letter A for an A with a macron, so not even a file of ASCII characters alone says what was compiled. A byte order mark shows an encoding
    /// that has every character.
    /// </summary>
    private string? UnknownGenerated()
    {
        if (!HasMark(Bytes))
        {
            return $"'{Path}' was written by a source generator without a byte order mark. Nothing says in which encoding the generator wrote it, and some encodings replace characters, "
                + "so what the compiler read is not known. The generator has to add its source as UTF-8 with a byte order mark (Encoding.UTF8).";
        }

        var text = Text(null, Encoding.UTF8, SourceHashAlgorithm.Sha256);
        var place = text.ToString().IndexOf(Replacement, StringComparison.Ordinal);
        return place < 0 ? null
            : $"'{Path}' was written by a source generator and has the character U+FFFD ({Place(text, place)}). It also replaces half of a surrogate pair, which no encoding can write, "
                + "so what the compiler read is not known. The generator has to write such a character as an escape sequence.";
    }

    /// <summary>The marks the compiler knows.</summary>
    private static bool HasMark(byte[] bytes)
        => new[] { Encoding.UTF8, Encoding.Unicode, Encoding.BigEndianUnicode }.Any(e => bytes.AsSpan().StartsWith(e.Preamble));

    private string FirstOutsideUtf8()
    {
        var read = 0;
        while (Rune.DecodeFromUtf8(Bytes.AsSpan(read), out _, out var length) == System.Buffers.OperationStatus.Done)
        {
            read += length;
        }

        return Place(SourceText.From(Encoding.UTF8.GetString(Bytes, 0, read)), null);
    }

    /// <summary>A place as an editor counts it; without one the end of the text.</summary>
    private static string Place(SourceText text, int? position)
    {
        var place = text.Lines.GetLinePosition(position ?? text.Length);
        return $"line {place.Line + 1}, column {place.Character + 1}";
    }
}
