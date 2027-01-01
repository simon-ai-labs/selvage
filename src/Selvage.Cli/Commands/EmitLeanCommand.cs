namespace Selvage.Cli.Commands;

/// <summary>Prints the Lean text of the contract of one rule.</summary>
public static class EmitLeanCommand
{
    public static async Task<int> RunAsync(Arguments a, CancellationToken ct)
    {
        var project = Path.GetFullPath(a.RequiredPath(OptionNames.Contracts));
        var configuration = a.Single(OptionNames.Configuration) ?? Defaults.Configuration;
        var framework = a.Single(OptionNames.Framework);
        var id = a.Required(OptionNames.Rule);
        a.RejectUnused();

        var contracts = await ContractProject.BindAsync(project, configuration, framework, ct).ConfigureAwait(false);
        if (contracts.Errors.Count > 0 || !contracts.Rules.TryGetValue(id, out var rule))
        {
            foreach (var error in contracts.Errors)
            {
                Console.Error.WriteLine(error);
            }

            Console.Error.WriteLine($"{Codes.ContractMissing}: The rule {id} is not present in the contract project.");
            return ExitCodes.TechnicalError;
        }

        // The proof file names classes and fields by their token. Without the DLL there is none, so the names stand here.
        Console.Out.Write(rule.Target.IsScalar && !rule.HasExact ? LeanEmitter.Contract(rule) : LeanEmitter.ProgramContract(rule, name => $"«{name}»", field => $"«{field}»"));
        return 0;
    }
}
