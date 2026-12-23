using Selvage.Cli.Pipeline;
using Selvage.Evidence;
using Selvage.Frontend.Emit;
using static Selvage.Cli.Constants;

namespace Selvage.Cli.Commands;

/// <summary>Prints the Lean text of the contract of one rule.</summary>
public static class EmitLeanCommand
{
    public static async Task<int> RunAsync(Arguments a)
    {
        var project = Path.GetFullPath(a.Required(OptionNames.Contracts));
        var configuration = a.Single(OptionNames.Configuration) ?? Defaults.Configuration;
        var framework = a.Single(OptionNames.Framework);
        var id = a.Required(OptionNames.Rule);
        a.RejectUnused();

        var contracts = await ContractProject.BindAsync(project, configuration, framework).ConfigureAwait(false);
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
        Console.Out.Write(rule.Target.IsScalar ? LeanEmitter.Contract(rule) : LeanEmitter.ProgramContract(rule, name => $"«{name}»", field => $"«{field}»"));
        return 0;
    }
}
