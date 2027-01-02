using System.Runtime.InteropServices;

namespace Selvage.Cli.Pipeline;

/// <summary>
/// Concrete executions of the identified DLL (LS-24, LS-25). The method runs in a
/// separate process with a time limit, never in the process of the pipeline. Observations can
/// refute a rule or confirm an admissible example; they prove nothing.
/// </summary>
public static class Prober
{
    /// <summary>What a child writes before the reason why it could not run the method.</summary>
    private const string OwnFailure = "probe: ";

    // A user-thrown OutOfMemoryException cannot be distinguished from allocation failure.
    private const string Exhausted = Counterexample.Throw + "System.OutOfMemoryException";
    private const string BesideOption = "--beside";
    private const string ServeOption = "--serve";

    /// <summary>
    /// Entry point of the child process: <c>probe dll type method types inputfile</c>, or <c>probe dll token inputfile</c> for a method
    /// that works on objects (<see cref="ObjectProber"/>). Before them can stand <c>--beside directory</c>: where the DLLs lie that this one refers to, if not next to it.
    /// </summary>
    /// <remarks>With <c>--serve</c> alone it reads one job after the other from its input until that ends (<see cref="ProbeChildren"/>).</remarks>
    public static int RunChild(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        // The three streams carry the jobs, the results and the messages of this tool, so the method gets none of them.
        var (jobs, results, messages) = (Console.In, Console.Out, Console.Error);
        try
        {
            return args is [ServeOption] ? Serve(jobs, results, messages) : RunJob(args, results, messages);
        }
        finally
        {
            Console.SetIn(jobs);
            Console.SetOut(results);
            Console.SetError(messages);
        }
    }

    /// <summary>Every job has a load context of its own, so the static fields of the DLL start from their first values.</summary>
    public static int Serve(TextReader jobs, TextWriter results, TextWriter messages)
    {
        while (jobs.ReadLine() is { } line)
        {
            var (mark, arguments) = JsonSerializer.Deserialize<ProbeChildren.Job>(line)!;
            using var answer = new StringWriter { NewLine = "\n" };
            var exit = RunJob([.. arguments], answer, messages);
            foreach (var result in answer.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                results.WriteLine(mark + result);
            }

            results.WriteLine(mark + ProbeChildren.End + exit.ToString(CultureInfo.InvariantCulture));
            results.Flush();
        }

        return 0;
    }

    private static int RunJob(string[] args, TextWriter results, TextWriter messages)
    {
        // Before each job: the method of the one before can have set others.
        Console.SetIn(TextReader.Null);
        Console.SetOut(TextWriter.Null);
        Console.SetError(TextWriter.Null);
        string? elsewhere = null;
        if (args is [BesideOption, var directoryOfOthers, ..])
        {
            (elsewhere, args) = (directoryOfOthers, args[2..]);
        }

        if (args.Length is not (3 or 5))
        {
            messages.WriteLine(OwnFailure + "three or five arguments expected.");
            return 4;
        }

        string? missing = null, missingNative = null;
        // What only this machine lacks says nothing about the method.
        bool Lacks(Exception? thrown)
        {
            for (; thrown is not null; thrown = thrown.InnerException)
            {
                if ((thrown is FileNotFoundException ? missing : thrown is DllNotFoundException ? missingNative : null) is { } lack)
                {
                    messages.WriteLine(OwnFailure + lack);
                    return true;
                }
            }

            return false;
        }

        try
        {
            var context = new AssemblyLoadContext("probe", isCollectible: false);
            var directory = elsewhere ?? Path.GetDirectoryName(Path.GetFullPath(args[0]))!;
            string PathOf(AssemblyName name) => Path.Combine(directory, name.Name + ".dll");

            Assembly? Load(string path)
            {
                var image = File.ReadAllBytes(path);
                try
                {
                    // Asked for again, the runtime gives the assembly it has: for the same path, and for a stream with the same MVID.
                    return ProbeImage.Adapted(image, RuntimeInformation.ProcessArchitecture) is { } adapted
                        ? context.LoadFromStream(new MemoryStream(adapted)) : context.LoadFromAssemblyPath(path);
                }
                catch (Exception e) when ((e is FileLoadException or BadImageFormatException) && ProbeImage.IsForeign(e, image, RuntimeInformation.ProcessArchitecture))
                {
                    missing = ProbeImage.Refusal(Path.GetFileName(path), image, RuntimeInformation.ProcessArchitecture);
                    return null;
                }
            }

            context.Resolving += (_, name) =>
            {
                var candidate = PathOf(name);
                if (File.Exists(candidate))
                {
                    return Load(candidate);
                }

                missing = "The method needs the assembly '" + name.Name + "', which is not next to the DLL.";
                return null;
            };
            context.ResolvingUnmanagedDll += (_, name) =>
            {
                missingNative = "The method needs the native library '" + name + "', which this machine cannot load.";
                return IntPtr.Zero;
            };
            if (Load(Path.GetFullPath(args[0])) is not { } assembly)
            {
                messages.WriteLine(OwnFailure + missing);
                return 4;
            }

            if (args.Length == 3)
            {
                return ObjectProber.RunChild(assembly, int.Parse(args[1], CultureInfo.InvariantCulture), File.ReadLines(args[2]), results, Lacks) ? 0 : 4;
            }

            var type = assembly.GetType(args[1].Replace('/', '+'), throwOnError: true)!;
            var types = args[3].Length == 0 ? [] : args[3].Split(',').Select(n => ClrType(n, assembly, PathOf)).ToArray();
            var method = type.GetMethod(args[2], BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, types, null)
                ?? throw new MissingMethodException(args[1], args[2]);
            foreach (var line in File.ReadLines(args[4]))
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
                    results.WriteLine("ok " + Format(result));
                }
                catch (TargetInvocationException e)
                {
                    if (Lacks(e.InnerException))
                    {
                        return 4;
                    }

                    results.WriteLine("throw " + (e.InnerException?.GetType().FullName ?? "unknown"));
                }
            }

            return 0;
        }
        catch (Exception e) when (e is IOException or BadImageFormatException or TypeLoadException or MissingMethodException or FormatException or ArgumentException or FileLoadException)
        {
            if (!Lacks(e))
            {
                messages.WriteLine(OwnFailure + e.GetType().Name + ": " + e.Message);
            }

            return 4;
        }
    }

    private static Type ClrType(string name, Assembly assembly, Func<AssemblyName, string> beside) => name switch
    {
        "Bool" => typeof(bool),
        "Single" => typeof(float),
        "Double" => typeof(double),
        "Decimal" => typeof(decimal),
        "Numerics.BigInteger" => typeof(BigInteger),
        _ when IrNumbers.Parse("System." + name) is { } number => typeof(int).Assembly.GetType(number.ClrName())!,
        _ => Enumerable.Repeat(assembly, 1).Concat(Neighbours(assembly, beside)).Select(a => a.GetType(name.Replace('/', '+'))).FirstOrDefault(t => t is { IsEnum: true })
            ?? throw new FormatException("Unknown type " + name),
    };

    /// <summary>The referenced assemblies that lie next to the DLL; one of them can declare an enum of the signature.</summary>
    /// <param name="beside">The place next to the DLL. An adapted image does not know where its file is.</param>
    private static IEnumerable<Assembly> Neighbours(Assembly assembly, Func<AssemblyName, string> beside)
        => assembly.GetReferencedAssemblies().Where(r => File.Exists(beside(r)))
            .Select(r => AssemblyLoadContext.GetLoadContext(assembly)!.LoadFromAssemblyName(r));

    internal static object Parse(Type type, string text)
    {
        if (type == typeof(bool))
        {
            return text == "true";
        }

        if (type.IsEnum)
        {
            return Enum.ToObject(type, Parse(Enum.GetUnderlyingType(type), text));
        }

        if (type == typeof(char))
        {
            return (char)ushort.Parse(text, CultureInfo.InvariantCulture);
        }

        if (type == typeof(BigInteger))
        {
            return BigInteger.Parse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        }

        if (type == typeof(decimal))
        {
            return decimal.Parse(text.TrimEnd('m'), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
        }

        // For an integer type this reads the text and refuses a number out of range.
        return Convert.ChangeType(text, type, CultureInfo.InvariantCulture);
    }

    internal static string Format(object? value) => value switch
    {
        bool b => b ? "true" : "false",
        Enum e => e.ToString("D"),
        decimal d => IrDecimal.Text(IrDecimal.Units(d)),
        char c => ((ushort)c).ToString(CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        null => "void",
        _ => value.ToString() ?? "",
    };

    public sealed record Outcome(bool Returned, string Text);

    /// <summary>
    /// The environment in which the runtime compiles every method with full optimisation at its first call. With the default settings
    /// the probe, which calls the method once per input, mostly runs unoptimised code; production runs the optimised one.
    /// </summary>
    public static IReadOnlyDictionary<string, string?> Optimised { get; } = new Dictionary<string, string?> { ["DOTNET_TieredCompilation"] = "0" };

    /// <summary>
    /// The default settings of the runtime. The tool itself runs without the profile the runtime collects (<c>TieredPGO</c>), and its child process
    /// would inherit that; the method under test runs as it does elsewhere. A value the user has set is kept.
    /// </summary>
    internal static IReadOnlyDictionary<string, string?> Standard { get; } = new Dictionary<string, string?>
    {
        ["DOTNET_TieredPGO"] = Environment.GetEnvironmentVariable("DOTNET_TieredPGO") is { Length: > 0 } set ? set : "1",
    };

    /// <summary>
    /// The first input for which the unoptimised and the optimised code of the same method end differently, as a message, or null. The two are
    /// one method to the model, so such a difference contradicts assumption A3 (docs/assumptions.md).
    /// </summary>
    /// <param name="inputs">The inputs as the reader sees them.</param>
    /// <param name="unoptimised">How the method ended with the default settings, in the order of the inputs.</param>
    /// <param name="optimised">How it ended with <see cref="Optimised"/>.</param>
    /// <param name="subject">The name of what ran (<see cref="Counterexample.Subject"/>).</param>
    public static string? Divergence(IEnumerable<string> inputs, IEnumerable<string> unoptimised, IEnumerable<string> optimised, string subject)
        => inputs.Zip(unoptimised, optimised).Where(r => r.Second != Exhausted && r.Third != Exhausted && r.Second != r.Third).Select(r =>
            $"Input ({r.First}): {subject} {Counterexample.Does(r.Second)} with the default settings of the runtime and {Counterexample.Does(r.Third)} with optimised code. "
            + "The runtime does not execute the instructions as ECMA-335 describes them, or the method depends on more than its input; no proof about it can be relied on.").FirstOrDefault();

    /// <summary>Executes the target method for all inputs in a child process.</summary>
    /// <param name="beside">The directory of the DLLs that this one refers to; null if they are next to it.</param>
    /// <param name="children">Children that run other rules as well, or null for a process of its own.</param>
    public static async Task<(IReadOnlyList<Outcome>? Outcomes, string? Error, int? EndedAt)> ExecuteAsync(
        string assemblyPath, string declaringType, string method, IReadOnlyList<string> parameterTypes,
        IReadOnlyList<IReadOnlyList<string>> inputs, string workDirectory, TimeSpan timeout, CancellationToken ct,
        IReadOnlyDictionary<string, string?>? environment = null, string? beside = null, ProbeChildren? children = null)
    {
        var (lines, error, endedAt) = await RunAsync([.. Beside(beside), Path.GetFullPath(assemblyPath), declaringType, method, string.Join(',', parameterTypes)],
            inputs.Select(i => string.Join(' ', i)).ToList(), inputs.Count, workDirectory, timeout, ct, environment, children).ConfigureAwait(false);
        if (lines is null)
        {
            return (null, error, endedAt);
        }

        if (lines.FirstOrDefault(l => !l.StartsWith("ok ", StringComparison.Ordinal) && !l.StartsWith("throw ", StringComparison.Ordinal)) is { } unknown)
        {
            return (null, $"The probe process returned the unreadable result '{unknown}'.", null);
        }

        return (lines.Select(l => l.StartsWith("ok ", StringComparison.Ordinal) ? new Outcome(true, l[3..]) : new Outcome(false, l)).ToList(), null, null);
    }

    internal static IReadOnlyList<string> Beside(string? directory) => directory is null ? [] : [BesideOption, directory];

    /// <summary>The DLL of this tool, for a process that starts it again.</summary>
    internal static string Self => typeof(Prober).Assembly.Location;

    /// <summary>The <c>dotnet</c> that runs this process, if one does.</summary>
    internal static string Host => Environment.ProcessPath is { } p && Path.GetFileNameWithoutExtension(p).Equals(Tools.Dotnet, StringComparison.OrdinalIgnoreCase) ? p : Tools.Dotnet;

    private static IReadOnlyList<string> Again => ["exec", "--roll-forward", "LatestMajor", Self, CommandNames.Probe];

    /// <summary>Starts a child that waits for jobs. It ends with its input, so also after this process. A method that it runs at that moment goes on only on macOS; elsewhere the system ends the child with this process.</summary>
    internal static Process? StartServer(string workDirectory, IReadOnlyDictionary<string, string?> settings)
        => ProcessRunner.StartOpen(Host, [.. Again, ServeOption], workDirectory, settings);

    /// <summary>Starts the child process with an input file; every input gives one line.</summary>
    /// <returns>
    /// The lines, or why there are none. EndedAt is then the position of the input at which the process ended; null if it is not known, if the child
    /// itself says why it could not run the method, and for an answer from <paramref name="children"/>.
    /// </returns>
    internal static async Task<(string[]? Lines, string? Error, int? EndedAt)> RunAsync(IReadOnlyList<string> target, IReadOnlyList<string> input, int expected,
        string workDirectory, TimeSpan timeout, CancellationToken ct, IReadOnlyDictionary<string, string?>? environment = null, ProbeChildren? children = null)
    {
        var inputFile = Path.Combine(workDirectory, JobFile.ProbeInput);
        // nosemgrep: csharp.lang.security.filesystem.unsafe-path-combine.unsafe-path-combine - fixed name in the work directory of the tool
        await RunFiles.WriteLinesAsync(inputFile, input, ct).ConfigureAwait(false);
        // Both JIT modes and both kinds of input use the same child-only 256 MiB managed heap limit.
        var settings = new Dictionary<string, string?>(environment ?? Standard)
        {
            ["DOTNET_GCHeapHardLimit"] = "0x10000000",
        };
        if (children is not null)
        {
            var (answer, problem) = await children.RunAsync([.. target, inputFile], Path.GetDirectoryName(workDirectory)!, timeout, ReferenceEquals(environment, Optimised), settings, ct).ConfigureAwait(false);
            // How much memory there is depends on the jobs before.
            return answer is null ? (null, problem, null)
                : answer.Length != expected || answer.Any(l => l.Contains("System.OutOfMemoryException", StringComparison.Ordinal)) ? (null, "The answer is not complete.", null)
                : (answer, null, null);
        }

        List<string> arguments = [.. Again, .. target, inputFile];
        var run = await ProcessRunner.RunAsync(Host, arguments, workDirectory, timeout, settings, ct).ConfigureAwait(false);
        if (!run.Started)
        {
            return (null, "The probe process could not be started: " + run.StandardError.Trim(), null);
        }

        var lines = run.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        // A method can still write to the raw stream, so the line of this tool need not be the first.
        var said = run.StandardError.Trim().Split('\n');
        var own = Array.Find(said, l => l.StartsWith(OwnFailure, StringComparison.Ordinal));
        int? endedAt = lines.Length < expected && own is null && !run.WroteTooMuch ? lines.Length : null;
        if (run.TimedOut)
        {
            return (null, $"The probe process exceeded the time budget of {timeout.TotalSeconds:F0} s and was terminated.", endedAt);
        }

        if (run.ExitCode != 0)
        {
            // After a crash the first line says what happened, and the stack of the runtime follows.
            return (null, "The probe process failed: " + (own ?? said[0]), endedAt);
        }

        if (lines.Length != expected)
        {
            return (null, $"The probe process returned {lines.Length} instead of {expected} results.", endedAt);
        }

        return (lines, null, null);
    }

    /// <summary>The names of the parameter types in a canonical signature.</summary>
    public static IReadOnlyList<string> TypeNames(string signature)
    {
        var inner = signature[(signature.IndexOf('(') + 1)..^1];
        var names = new List<string>();
        var (start, depth) = (0, 0);
        for (var at = 0; at < inner.Length; at++)
        {
            // A dictionary names two types.
            depth += inner[at] == '<' ? 1 : inner[at] == '>' ? -1 : 0;
            if (inner[at] == ',' && depth == 0)
            {
                names.Add(inner[start..at]);
                start = at + 1;
            }
        }

        return inner.Length == 0 ? [] : [.. names, inner[start..]];
    }

    /// <summary>For every parameter the values its enum names; none for another type.</summary>
    public static IReadOnlyList<IReadOnlyList<long>> Members(string signature, IReadOnlyDictionary<string, EnumFact> enums)
        => TypeNames(signature).Select(n => enums.TryGetValue(n, out var fact) ? fact.Values : []).ToList();

    /// <summary>
    /// Boundary values per type, constants of the contract with their neighbours, all catalog values and, for an enum parameter, its
    /// members (<paramref name="members"/>) besides the values without a name. Then, in addition and up to the same limit, inputs with the
    /// constants of the code (<paramref name="code"/>): they come last so that they take no place from the others.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<string>> Candidates(IrRule rule, IEnumerable<CatalogExample> examples, int limit = 4096,
        IReadOnlyList<IReadOnlyList<long>>? members = null, IEnumerable<long>? code = null)
    {
        var result = Selection(rule, examples, limit, members, []);
        if (code is not null)
        {
            var seen = result.Select(c => string.Join(' ', c)).ToHashSet(StringComparer.Ordinal);
            result.AddRange(Selection(rule, [], limit, members, code).Where(c => seen.Add(string.Join(' ', c))));
        }

        return result;
    }

    private static List<IReadOnlyList<string>> Selection(IrRule rule, IEnumerable<CatalogExample> examples, int limit, IReadOnlyList<IReadOnlyList<long>>? members, IEnumerable<long> code)
    {
        var constants = Constants(rule, code);
        var perParameter = new List<List<string>>();
        var small = SmallRanges.Of(rule);
        foreach (var (slot, index) in rule.Target.Declared.Select((s, i) => (s.Number, i)))
        {
            if (rule.Target.Declared[index].Scalar is IrType.Single or IrType.Double)
            {
                perParameter.Add(rule.Target.Declared[index].Scalar == IrType.Single
                    ? Floating(rule, IrType.Single, n => BitConverter.UInt32BitsToSingle((uint)n))
                    : Floating(rule, IrType.Double, n => BitConverter.UInt64BitsToDouble((ulong)n)));
                continue;
            }

            if (rule.Target.Declared[index].Scalar == IrType.BigInteger)
            {
                perParameter.Add(Exact(constants).ToList());
                continue;
            }

            if (rule.Target.Declared[index].Scalar == IrType.Decimal)
            {
                perParameter.Add(Decimals(rule, constants).ToList());
                continue;
            }

            if (slot is not { } number)
            {
                perParameter.Add(["false", "true"]);
                continue;
            }

            if (small is not null)
            {
                // Few enough to try every one of them.
                perParameter.Add(Enumerable.Range(0, (int)(small[index].High - small[index].Low) + 1).Select(n => (small[index].Low + n).ToString(CultureInfo.InvariantCulture)).ToList());
                continue;
            }

            var (min, max) = (number.Min(), number.Max());
            var values = new SortedSet<BigInteger> { min, min + 1, 0, 1, 2, 3, 7, 100, max / 2, max / 2 + 1, max - 1, max };
            values.UnionWith(new BigInteger[] { -2, -1 }.Concat((members?[index] ?? []).Select(m => (BigInteger)m)).Where(v => number.Contains(v)));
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

        // Every combination, or, when there are more than the limit, a selection spread over all of
        // them: a fixed step without a common divisor visits each combination at most once, so that
        // no parameter is stuck at its smallest values. The choice is the same in every run.
        var total = perParameter.Aggregate(BigInteger.One, (product, values) => product * values.Count);
        var step = BigInteger.One;
        if (total > limit)
        {
            step = total * 618 / 1000;
            while (BigInteger.GreatestCommonDivisor(step, total) != 1)
            {
                step++;
            }

            // First the inputs with the same value everywhere (as far as a type admits it): conditions that
            // tie all parameters to one value would otherwise be met only by chance.
            foreach (var value in perParameter.SelectMany(v => v).Distinct(StringComparer.Ordinal))
            {
                var equal = perParameter.Select(v => v.Contains(value) ? value : v.Contains("0") ? "0" : "false").ToArray();
                if (result.Count < limit && seen.Add(string.Join(' ', equal)))
                {
                    result.Add(equal);
                }
            }
        }

        var position = BigInteger.Zero;
        for (var visited = BigInteger.Zero; visited < total && result.Count < limit; visited++)
        {
            var arguments = new string[perParameter.Count];
            var rest = position;
            for (var parameter = perParameter.Count - 1; parameter >= 0; parameter--)
            {
                rest = BigInteger.DivRem(rest, perParameter[parameter].Count, out var choice);
                arguments[parameter] = perParameter[parameter][(int)choice];
            }

            if (seen.Add(string.Join(' ', arguments)))
            {
                result.Add(arguments);
            }

            position = (position + step) % total;
        }

        return result;
    }

    /// <summary>
    /// Values of a <c>BigInteger</c>: small numbers, the limits of <c>int</c> and <c>long</c> with the first number behind them, one of more than 64 bits,
    /// and the constants, the smallest amount first.
    /// </summary>
    internal static IEnumerable<string> Exact(IEnumerable<BigInteger> constants)
    {
        var far = BigInteger.One << 100;
        return constants.Concat([0, 1, 2, 3, 7, 100, -1, -2, -100, int.MaxValue, int.MaxValue + BigInteger.One, int.MinValue, int.MinValue - BigInteger.One,
            long.MaxValue, long.MaxValue + BigInteger.One, long.MinValue, long.MinValue - BigInteger.One, far, -far]).Distinct()
            .OrderBy(BigInteger.Abs).ThenBy(v => v.Sign < 0).Select(v => v.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// Values of a <c>decimal</c>: small amounts with and without digits behind the point, the limits with their neighbours, the whole numbers of the code
    /// and the constants of the contract with the numbers one hundredth and one unit beside them, the smallest amount first.
    /// </summary>
    internal static IEnumerable<string> Decimals(IrRule rule, IEnumerable<BigInteger> constants)
    {
        var cent = IrDecimal.One / 100;
        var most = IrDecimal.Units(decimal.MaxValue);
        List<BigInteger> values = [0, IrDecimal.One, -IrDecimal.One, 2 * IrDecimal.One, 100 * IrDecimal.One, IrDecimal.One / 2, cent, -cent, 1, -1, most, -most, most - IrDecimal.One, IrDecimal.One - most];
        values.AddRange(constants.Select(c => c * IrDecimal.One));
        CollectConstants(rule, (kind, value) =>
        {
            if (kind == IrType.Decimal)
            {
                values.AddRange([value, -value, value - cent, value + cent, value - 1, value + 1]);
            }
        });
        return values.Select(IrDecimal.Round).OfType<BigInteger>().Distinct().OrderBy(BigInteger.Abs).ThenBy(v => v.Sign < 0).Select(IrDecimal.Text);
    }

    private static List<string> Floating<T>(IrRule rule, IrType type, Func<BigInteger, T> decode) where T : IFloatingPointIeee754<T>
    {
        // Deduplicate the text, since numeric equality would lose the sign of zero.
        List<T> values = [T.NaN, T.NegativeInfinity, T.PositiveInfinity, T.Zero, T.NegativeZero,
            T.Epsilon, -T.Epsilon, T.BitDecrement(T.PositiveInfinity), T.BitIncrement(T.NegativeInfinity), -T.One, T.One, T.One / (T.One + T.One)];
        CollectConstants(rule, (kind, bits) =>
        {
            if (kind == type)
            {
                var value = decode(bits);
                values.AddRange([value, T.BitDecrement(value), T.BitIncrement(value)]);
            }
        });
        return values.Select(v => Format(v)).Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>The integer constants of the contract and those of the code, each with its neighbours.</summary>
    internal static SortedSet<BigInteger> Constants(IrRule rule, IEnumerable<long> code)
    {
        var constants = new SortedSet<BigInteger>();
        void Add(BigInteger n)
        {
            constants.Add(n - 1);
            constants.Add(n);
            constants.Add(n + 1);
        }

        foreach (var constant in code)
        {
            Add(constant);
        }

        CollectConstants(rule, (kind, value) =>
        {
            if (kind is not (IrType.Single or IrType.Double or IrType.Decimal))
            {
                Add(value);
            }
        });
        return constants;
    }

    private static void CollectConstants(IrRule rule, Action<IrType, BigInteger> add)
    {
        void Collect(IrExpr? e)
        {
            if (e is null)
            {
                return;
            }

            if (e is { Kind: IrKind.Const, Text: null } && e.Type != IrType.Bool)
            {
                add(e.Type, BigInteger.Parse(e.Value!, CultureInfo.InvariantCulture));
            }

            foreach (var child in e.Children)
            {
                Collect(child);
            }
        }

        Collect(rule.Requires);
        Collect(rule.Ensures);
        // What a clause asks of every entry (ADR-73).
        foreach (var items in rule.Observed)
        {
            Collect(items.Equal);
        }

        foreach (var asked in rule.Throws)
        {
            Collect(asked.Condition);
        }
    }

    public static IrValue ToValue(IrType type, string text) => type switch
    {
        IrType.Bool => IrValue.Of(text == "true"),
        IrType.Single => IrValue.Of(type, BitConverter.SingleToUInt32Bits(float.Parse(text, CultureInfo.InvariantCulture))),
        IrType.Double => IrValue.Of(type, BitConverter.DoubleToUInt64Bits(double.Parse(text, CultureInfo.InvariantCulture))),
        IrType.Decimal => IrValue.Of(type, IrDecimal.Parse(text) ?? throw new FormatException(text)),
        _ => IrValue.Of(type, BigInteger.Parse(text, CultureInfo.InvariantCulture)),
    };

    /// <summary>The message for an example with a value that its type does not write this way, otherwise null. A wrong number of values is reported by <see cref="Judge"/>.</summary>
    public static string? UnreadableExample(IrTarget target, IEnumerable<CatalogExample> examples)
    {
        static bool Readable(IrSlot slot, string text) => slot.Scalar == IrType.Bool ? text is "true" or "false"
            : slot.Scalar == IrType.Single ? float.TryParse(text, CultureInfo.InvariantCulture, out var f) && Format(f) == text
            : slot.Scalar == IrType.Double ? double.TryParse(text, CultureInfo.InvariantCulture, out var d) && Format(d) == text
            : slot.Scalar == IrType.Decimal ? IrDecimal.Parse(text) is not null
            : BigInteger.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) && n.ToString(CultureInfo.InvariantCulture) == text && slot.Number?.Contains(n) != false;
        return examples.Where(e => e.Args.Count == target.Parameters.Count)
            .FirstOrDefault(e => !e.Args.Zip(target.Declared).All(a => Readable(a.Second, a.First)) || (e.Expect is not null && !Readable(target.Result, e.Expect))) is { } example
                ? $"Example ({string.Join(", ", example.Args)}){(example.Expect is null ? "" : " with the expected value " + example.Expect)} contains a value that is not one of its type (true, false or a plain number in range)."
                : null;
    }

    /// <summary>Whether the precondition of the rule admits the input; only then the rule says something about it.</summary>
    public static bool InDomain(IrRule rule, IReadOnlyList<string> args)
        => rule.Requires is null || IrEvaluator.Evaluate(rule.Requires, args.Select((a, i) => ToValue(rule.Target.Parameters[i], a)).ToList(), null).IsTrue;

    /// <summary>
    /// The input that a SAT solver named (<c>Selvage.Program.Oracle</c>), in the notation of the search. Null if it named none, or one that is
    /// no value of its type. It is a guess: only the DLL says whether it violates the rule. An input the solver leaves out does not matter to it.
    /// </summary>
    public static IReadOnlyList<string>? Suggested(IReadOnlyDictionary<int, ulong> answer, IReadOnlyList<IrSlot> parameters)
    {
        ArgumentNullException.ThrowIfNull(answer);
        ArgumentNullException.ThrowIfNull(parameters);
        if (answer.Count == 0)
        {
            return null;
        }

        // The model holds a number of 32 or 64 bits with a sign; the unsigned types read the same bits without one.
        static BigInteger Read(IrNumber? number, long held)
            => held < 0 && number is (IrNumber.UInt32 or IrNumber.UInt64) ? held + (BigInteger.One << number.Value.Bits()) : held;
        // A BigInteger or a decimal is no number of the solver; its place holds 0 then.
        var values = parameters.Select((slot, i) => (slot.Number, IsBool: slot.Scalar == IrType.Bool, IsDecimal: slot.Scalar == IrType.Decimal, Value: Read(slot.Number, unchecked((long)answer.GetValueOrDefault(i))))).ToList();
        return values.Exists(v => v.IsBool ? v.Value != 0 && v.Value != 1 : v.Number?.Contains(v.Value) == false) ? null
            : values.Select(v => v.IsBool ? (v.Value.IsOne ? "true" : "false") : v.IsDecimal ? "0m" : v.Value.ToString(CultureInfo.InvariantCulture)).ToList();
    }

    /// <summary>Whether an execution ends as the rule asks: in the named exception, or with a return that satisfies the postcondition.</summary>
    /// <param name="threw">The exception as <c>throw System.X</c>, or null after a return.</param>
    internal static bool Ends(IrOutcome asked, string? threw, Func<bool> satisfies)
        => asked.IsDefined && (asked.Exception is { } exception ? threw == Counterexample.Throw + exception : threw is null && satisfies());

    /// <summary>The counterexample with the <c>Spec.Throws</c> that is violated, if it is one.</summary>
    internal static Counterexample Blame(Counterexample found, IrOutcome asked, IReadOnlyList<SourceTrace.Place>? throws)
        => asked.Clause < 0 || throws is null ? found : found with
        {
            Expected = asked.Exception is { } exception ? Counterexample.Throw + exception : null,
            Violated = new SourcePlace(throws[asked.Clause].File, throws[asked.Clause].Line, throws[asked.Clause].Column, throws[asked.Clause].Text),
            ClauseOverflows = asked.Overflows ? true : null,
        };

    /// <summary>
    /// Compares the executions with the contract and the examples. <paramref name="rule"/> is null
    /// for named statements; then only the examples of the catalog count.
    /// </summary>
    /// <param name="throws">Where the conditions of <see cref="IrRule.Throws"/> are written.</param>
    public static Observations Judge(IrRule? rule, IReadOnlyList<IrType> parameters, IrType returns,
        IReadOnlyList<CatalogExample> examples, IReadOnlyList<IReadOnlyList<string>> inputs, IReadOnlyList<Outcome> outcomes, IReadOnlyList<SourceTrace.Place>? throws = null)
    {
        var byInput = new Dictionary<string, Outcome>(StringComparer.Ordinal);
        for (var i = 0; i < inputs.Count; i++)
        {
            byInput[string.Join(' ', inputs[i])] = outcomes[i];
        }

        bool Satisfies(IReadOnlyList<string> args, string result)
        {
            var values = args.Select((a, i) => ToValue(parameters[i], a)).ToList();
            return IrEvaluator.Evaluate(rule.Ensures, values, ToValue(returns, result)).IsTrue;
        }

        var confirmed = 0;
        string? conflict = null;
        Counterexample? counterexample = null;
        foreach (var example in examples)
        {
            if (example.Args.Count != parameters.Count)
            {
                conflict ??= $"Example ({string.Join(", ", example.Args)}) has the wrong arity.";
                continue;
            }

            bool? domain = rule is null ? null : InDomain(rule, example.Args);
            if (example.Expect is null)
            {
                if (domain == true)
                {
                    conflict ??= $"Example ({string.Join(", ", example.Args)}) is meant to be outside the contract, but the precondition admits it.";
                }

                continue;
            }

            if (domain == false)
            {
                conflict ??= $"Example ({string.Join(", ", example.Args)}) is meant to be admissible, but the precondition excludes it.";
                continue;
            }

            if (rule is not null && !Satisfies(example.Args, example.Expect))
            {
                conflict ??= $"The expected value {example.Expect} of the example ({string.Join(", ", example.Args)}) does not satisfy the postcondition.";
                continue;
            }

            var outcome = byInput[string.Join(' ', example.Args)];
            if (outcome.Text == Exhausted)
            {
                continue;
            }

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
                if (outcomes[i].Text == Exhausted || !InDomain(rule, inputs[i]))
                {
                    continue;
                }

                inDomain++;
                var asked = IrEvaluator.Outcome(rule, inputs[i].Select((a, n) => ToValue(parameters[n], a)).ToList());
                if (counterexample is null && !Ends(asked, outcomes[i].Returned ? null : outcomes[i].Text, () => Satisfies(inputs[i], outcomes[i].Text)))
                {
                    counterexample = Blame(new Counterexample { Args = inputs[i].ToList(), Actual = outcomes[i].Text, Source = "boundary-search" }, asked, throws);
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
