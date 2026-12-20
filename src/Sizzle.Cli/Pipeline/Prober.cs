using System.Globalization;
using System.Numerics;
using System.Reflection;
using System.Runtime.Loader;
using Sizzle.Backend.LeanCil;
using Sizzle.Evidence;
using Sizzle.Frontend.Ir;

namespace Sizzle.Cli.Pipeline;

/// <summary>
/// Konkrete Ausfuehrungen der identifizierten DLL (LS-24, LS-25). Die Methode laeuft in einem
/// getrennten Prozess mit Zeitgrenze, nie im Prozess der Pipeline. Beobachtungen koennen eine
/// Regel widerlegen oder einen zulaessigen Fachfall bestaetigen; sie beweisen nichts.
/// </summary>
public static class Prober
{
    /// <summary>Einstieg des Kindprozesses: <c>probe dll typ methode typen eingabedatei</c>.</summary>
    public static int RunChild(string[] args)
    {
        if (args.Length != 5)
        {
            Console.Error.WriteLine("probe: fuenf Argumente erwartet.");
            return 4;
        }

        try
        {
            var context = new AssemblyLoadContext("probe", isCollectible: false);
            var directory = Path.GetDirectoryName(Path.GetFullPath(args[0]))!;
            context.Resolving += (c, name) =>
            {
                var candidate = Path.Combine(directory, name.Name + ".dll");
                return File.Exists(candidate) ? c.LoadFromAssemblyPath(candidate) : null;
            };
            var assembly = context.LoadFromAssemblyPath(Path.GetFullPath(args[0]));
            var type = assembly.GetType(args[1].Replace('/', '+'), throwOnError: true)!;
            var types = args[3].Length == 0 ? [] : args[3].Split(',').Select(ClrType).ToArray();
            var method = type.GetMethod(args[2], BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, types, null)
                ?? throw new MissingMethodException(args[1], args[2]);
            foreach (var line in File.ReadAllLines(args[4]))
            {
                var parts = line.Length == 0 ? [] : line.Split(' ');
                var values = new object[types.Length];
                for (var i = 0; i < types.Length; i++)
                {
                    values[i] = Parse(types[i], parts[i]);
                }

                try
                {
                    var result = method.Invoke(null, values);
                    Console.Out.WriteLine("ok " + Format(result));
                }
                catch (TargetInvocationException e)
                {
                    Console.Out.WriteLine("throw " + (e.InnerException?.GetType().FullName ?? "unknown"));
                }
            }

            return 0;
        }
        catch (Exception e) when (e is IOException or BadImageFormatException or TypeLoadException or MissingMethodException or FormatException or ArgumentException or FileLoadException)
        {
            Console.Error.WriteLine("probe: " + e.GetType().Name + ": " + e.Message);
            return 4;
        }
    }

    private static Type ClrType(string name) => name switch
    {
        "Bool" => typeof(bool),
        "Int32" => typeof(int),
        "Int64" => typeof(long),
        _ => throw new FormatException("Unbekannter Typ " + name),
    };

    private static object Parse(Type type, string text)
    {
        // Jeder Zweig wird einzeln geboxt: ein gemeinsamer Bedingungsausdruck wuerde int zu long erweitern.
        if (type == typeof(bool))
        {
            return text == "true";
        }

        if (type == typeof(int))
        {
            return int.Parse(text, CultureInfo.InvariantCulture);
        }

        return long.Parse(text, CultureInfo.InvariantCulture);
    }

    private static string Format(object? value) => value switch
    {
        bool b => b ? "true" : "false",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        null => "void",
        _ => value.ToString() ?? "",
    };

    public sealed record Outcome(bool Returned, string Text);

    /// <summary>Fuehrt die Zielmethode fuer alle Eingaben in einem Kindprozess aus.</summary>
    public static async Task<(IReadOnlyList<Outcome>? Outcomes, string? Error)> ExecuteAsync(
        string assemblyPath, string declaringType, string method, IReadOnlyList<IrType> parameters,
        IReadOnlyList<IReadOnlyList<string>> inputs, string workDirectory, TimeSpan timeout, CancellationToken ct)
    {
        var inputFile = Path.Combine(workDirectory, "probe-input.txt");
        await File.WriteAllLinesAsync(inputFile, inputs.Select(i => string.Join(' ', i)), ct).ConfigureAwait(false);
        var self = typeof(Prober).Assembly.Location;
        var host = Environment.ProcessPath is { } p && Path.GetFileNameWithoutExtension(p).Equals("dotnet", StringComparison.OrdinalIgnoreCase) ? p : "dotnet";
        var arguments = new List<string>
        {
            "exec", "--roll-forward", "LatestMajor", self, "probe",
            Path.GetFullPath(assemblyPath), declaringType, method, string.Join(',', parameters), inputFile,
        };
        var run = await ProcessRunner.RunAsync(host, arguments, workDirectory, timeout, null, ct).ConfigureAwait(false);
        if (!run.Started)
        {
            return (null, "Der Probeprozess liess sich nicht starten: " + run.StandardError.Trim());
        }

        if (run.TimedOut)
        {
            return (null, $"Der Probeprozess ueberschritt das Zeitbudget von {timeout.TotalSeconds:F0} s und wurde beendet.");
        }

        if (run.ExitCode != 0)
        {
            return (null, "Der Probeprozess scheiterte: " + run.StandardError.Trim());
        }

        var lines = run.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length != inputs.Count)
        {
            return (null, $"Der Probeprozess lieferte {lines.Length} statt {inputs.Count} Ergebnisse.");
        }

        return (lines.Select(l => l.StartsWith("ok ", StringComparison.Ordinal) ? new Outcome(true, l[3..]) : new Outcome(false, l)).ToList(), null);
    }

    /// <summary>Grenzwerte je Typ, Konstanten des Vertrags mit Nachbarn, alle Katalogwerte.</summary>
    public static IReadOnlyList<IReadOnlyList<string>> Candidates(IrRule rule, IEnumerable<CatalogExample> examples, int limit = 4096)
    {
        var constants = new SortedSet<BigInteger>();
        void Collect(IrExpr? e)
        {
            if (e is null)
            {
                return;
            }

            if (e.Kind == IrKind.Const && e.Type != IrType.Bool)
            {
                var n = BigInteger.Parse(e.Value!, CultureInfo.InvariantCulture);
                constants.Add(n - 1);
                constants.Add(n);
                constants.Add(n + 1);
            }

            foreach (var child in e.Children)
            {
                Collect(child);
            }
        }

        Collect(rule.Requires);
        Collect(rule.Ensures);
        var perParameter = new List<List<string>>();
        foreach (var type in rule.Target.Parameters)
        {
            if (type == IrType.Bool)
            {
                perParameter.Add(["false", "true"]);
                continue;
            }

            var (min, max) = type == IrType.Int32 ? ((BigInteger)int.MinValue, (BigInteger)int.MaxValue) : (long.MinValue, long.MaxValue);
            var values = new SortedSet<BigInteger> { min, min + 1, -2, -1, 0, 1, 2, 3, 7, 100, max / 2, max / 2 + 1, max - 1, max };
            foreach (var constant in constants.Where(c => c >= min && c <= max))
            {
                values.Add(constant);
            }

            perParameter.Add(values.Select(v => v.ToString(CultureInfo.InvariantCulture)).ToList());
        }

        var result = new List<IReadOnlyList<string>>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var example in examples.Where(e => e.Args.Count == rule.Target.Parameters.Count))
        {
            if (seen.Add(string.Join(' ', example.Args)))
            {
                result.Add(example.Args);
            }
        }

        void Product(int index, List<string> current)
        {
            if (result.Count >= limit)
            {
                return;
            }

            if (index == perParameter.Count)
            {
                if (seen.Add(string.Join(' ', current)))
                {
                    result.Add(current.ToList());
                }

                return;
            }

            foreach (var value in perParameter[index])
            {
                current.Add(value);
                Product(index + 1, current);
                current.RemoveAt(current.Count - 1);
            }
        }

        Product(0, []);
        return result;
    }

    public static IrValue ToValue(IrType type, string text) => type switch
    {
        IrType.Bool => IrValue.Of(text == "true"),
        _ => IrValue.Of(type, BigInteger.Parse(text, CultureInfo.InvariantCulture)),
    };

    /// <summary>
    /// Vergleicht die Ausfuehrungen mit Vertrag und Fachfaellen. <paramref name="rule"/> ist null
    /// bei benannten Aussagen; dann zaehlen nur die Fachfaelle des Katalogs.
    /// </summary>
    public static Observations Judge(IrRule? rule, IReadOnlyList<IrType> parameters, IrType returns,
        IReadOnlyList<CatalogExample> examples, IReadOnlyList<IReadOnlyList<string>> inputs, IReadOnlyList<Outcome> outcomes)
    {
        var byInput = new Dictionary<string, Outcome>(StringComparer.Ordinal);
        for (var i = 0; i < inputs.Count; i++)
        {
            byInput[string.Join(' ', inputs[i])] = outcomes[i];
        }

        bool? InDomain(IReadOnlyList<string> args)
        {
            if (rule is null)
            {
                return null;
            }

            var values = args.Select((a, i) => ToValue(parameters[i], a)).ToList();
            return rule.Requires is null || IrEvaluator.Evaluate(rule.Requires, values, null).IsTrue;
        }

        bool Satisfies(IReadOnlyList<string> args, string result)
        {
            var values = args.Select((a, i) => ToValue(parameters[i], a)).ToList();
            return IrEvaluator.Evaluate(rule!.Ensures, values, ToValue(returns, result)).IsTrue;
        }

        var confirmed = 0;
        string? conflict = null;
        Counterexample? counterexample = null;
        foreach (var example in examples)
        {
            if (example.Args.Count != parameters.Count)
            {
                conflict ??= $"Fachfall ({string.Join(", ", example.Args)}) hat die falsche Stelligkeit.";
                continue;
            }

            var domain = InDomain(example.Args);
            if (example.Expect is null)
            {
                if (domain == true)
                {
                    conflict ??= $"Fachfall ({string.Join(", ", example.Args)}) soll ausserhalb des Vertrags liegen, die Vorbedingung laesst ihn aber zu.";
                }

                continue;
            }

            if (domain == false)
            {
                conflict ??= $"Fachfall ({string.Join(", ", example.Args)}) soll zulaessig sein, die Vorbedingung schliesst ihn aber aus.";
                continue;
            }

            if (rule is not null && !Satisfies(example.Args, example.Expect))
            {
                conflict ??= $"Der Sollwert {example.Expect} des Fachfalls ({string.Join(", ", example.Args)}) erfuellt die Nachbedingung nicht.";
                continue;
            }

            var outcome = byInput[string.Join(' ', example.Args)];
            if (outcome.Returned && outcome.Text == example.Expect)
            {
                confirmed++;
            }
            else
            {
                counterexample ??= new Counterexample { Args = example.Args.ToList(), Expected = example.Expect, Actual = outcome.Text, Source = "catalog-example" };
            }
        }

        var inDomain = 0;
        if (rule is not null)
        {
            for (var i = 0; i < inputs.Count; i++)
            {
                if (InDomain(inputs[i]) != true)
                {
                    continue;
                }

                inDomain++;
                if (counterexample is null && !(outcomes[i].Returned && Satisfies(inputs[i], outcomes[i].Text)))
                {
                    counterexample = new Counterexample { Args = inputs[i].ToList(), Actual = outcomes[i].Text, Source = "boundary-search" };
                }
            }
        }

        return new Observations
        {
            CandidatesTried = inputs.Count,
            InDomain = inDomain,
            ExamplesConfirmed = confirmed,
            Counterexample = counterexample,
            ExampleConflict = conflict,
        };
    }
}
