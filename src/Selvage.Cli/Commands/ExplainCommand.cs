namespace Selvage.Cli.Commands;

/// <summary>Prints what a diagnostic means, with an example and what to do. It needs no project, no toolchain lock and no network.</summary>
public static class ExplainCommand
{
    /// <param name="codes">The codes to explain. Without one all of them are listed.</param>
    public static int Run(string[] codes)
    {
        if (codes.Length == 0)
        {
            foreach (var known in Explanations.All)
            {
                Console.Out.WriteLine($"{known.Code}  {known.Summary}");
            }

            return 0;
        }

        // An unknown code next to a known one must not be overlooked, so nothing is printed before all are found.
        var found = codes.Select(c => Explanations.Of(c) ?? throw new UsageException($"Unknown diagnostic '{c}'. 'selvage explain' lists all codes.")).ToList();
        Console.Out.WriteLine(string.Join("\n\n", found.Select(e => e.Text)));
        return 0;
    }
}
