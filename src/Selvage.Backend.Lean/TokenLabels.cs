namespace Selvage.Backend.Lean;

/// <summary>
/// The numbers a proof file uses for metadata tokens (ADR-46). A token is the number of a row and moves when a member in front is added. One that the bytes of a body hold stays, because
/// Lean reads these bytes. Every other one only ties the entries of the tables together, so it gets the next free number in the order in which the file names them, and the file
/// stays the same wherever the method and its types stand in the DLL. The numbers depend on nothing but the program. Whatever writes a token into a proof file asks for it here.
/// </summary>
public sealed class TokenLabels
{
    private readonly Dictionary<int, int> _labels = [];

    public TokenLabels(ProgramImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        // Every four bytes in a row: more than the operands, the headers and the tables of the exceptions, and one too many only costs a label.
        var inBytes = new HashSet<int>();
        foreach (var body in image.Methods.Select(m => m.Body))
        {
            for (var i = 0; i + 4 <= body.Length; i++)
            {
                inBytes.Add(body[i] | (body[i + 1] << 8) | (body[i + 2] << 16) | (body[i + 3] << 24));
            }
        }

        // A constant in the code could have the number of a label. Then no token gets one.
        if (inBytes.Any(b => (b & ~0xFFFFFF) == SyntheticTokens.Labels))
        {
            return;
        }

        ProgramText.Section(new StringBuilder(), image, "", token =>
        {
            // 0 stands for none, and from the first literal on the numbers are those of the model, which Lean computes with.
            if (token is > 0 and < SyntheticTokens.Literals && !inBytes.Contains(token) && !_labels.ContainsKey(token))
            {
                _labels[token] = SyntheticTokens.Labels + _labels.Count + 1;
            }

            return "";
        });
    }

    /// <summary>The number for a token of the DLL. A token that the tables do not name keeps its own.</summary>
    public int Of(int token) => _labels.GetValueOrDefault(token, token);

    /// <summary>The same as Lean text.</summary>
    public string Text(int token) => ProgramText.Token(Of(token));

    /// <summary>The tokens that have a label.</summary>
    public IReadOnlyCollection<int> Labelled => _labels.Keys;
}
