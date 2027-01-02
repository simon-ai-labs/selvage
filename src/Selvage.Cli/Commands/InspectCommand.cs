namespace Selvage.Cli.Commands;

/// <summary>Prints the identity of an assembly and its static methods, or the identity of one method.</summary>
public static class InspectCommand
{
    public static int Run(Arguments a)
    {
        var path = a.Positional(0) is { } given && !Arguments.IsBlank(given) ? given : throw new UsageException("inspect expects the path of an assembly.");
        var signature = a.Single(OptionNames.Method);
        a.RejectUnused();

        AssemblyFacts facts;
        try
        {
            facts = AssemblyInspector.Inspect(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or BadImageFormatException)
        {
            Console.Error.WriteLine($"{Codes.TargetNotFound}: {ForeignText.OneLine(e.Message)}");
            return ExitCodes.TechnicalError;
        }

        if (signature is not null)
        {
            var resolution = AssemblyInspector.Resolve(facts, signature, instance: null);
            if (resolution.Subject is null)
            {
                Console.Error.WriteLine($"{resolution.Code}: {ForeignText.OneLine(resolution.Message ?? "")}");
                return ExitCodes.TechnicalError;
            }

            Console.Out.Write(EvidenceJson.Write(resolution.Subject));
            return 0;
        }

        Console.Out.WriteLine($"Assembly   {ForeignText.OneLine(facts.Name)}");
        Console.Out.WriteLine($"SHA-256    {facts.Sha256}");
        Console.Out.WriteLine($"MVID       {facts.Mvid}");
        Console.Out.WriteLine($"Profile    {ForeignText.OneLine($"{facts.TargetFramework}/{facts.Configuration}")}");
        foreach (var (name, digest) in facts.References)
        {
            Console.Out.WriteLine($"Reference  {ForeignText.OneLine(name)} {digest}");
        }

        foreach (var method in facts.Methods.Where(m => m.HasBody && !m.Signature.Contains("::.", StringComparison.Ordinal)))
        {
            Console.Out.WriteLine($"{method.Token}  {ForeignText.OneLine(method.Signature)}");
        }

        return 0;
    }
}
