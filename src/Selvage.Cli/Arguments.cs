namespace Selvage.Cli;

/// <summary>Simple, strict argument parsing: what no command asked for is an error.</summary>
public sealed class Arguments
{
    private readonly Dictionary<string, List<string>> _options = new(StringComparer.Ordinal);
    private readonly List<string> _positional = [];
    private readonly HashSet<string> _used = new(StringComparer.Ordinal);
    private int _usedPositional;
    private static readonly HashSet<string> Flags = new(StringComparer.Ordinal) { OptionNames.Check, OptionNames.Configure, OptionNames.Yes, OptionNames.IfPrepared, OptionNames.NoProbe, OptionNames.Reuse, OptionNames.SecondKernel, OptionNames.RequireApproval, OptionNames.NoHints, OptionNames.Timings, OptionNames.LocalProofs, OptionNames.Trust, "stdio" };

    public static Arguments Parse(string[] args)
    {
        var result = new Arguments();
        for (var i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal))
            {
                result._positional.Add(args[i]);
                continue;
            }

            var name = args[i][2..];
            if (!result._options.TryGetValue(name, out var values))
            {
                result._options[name] = values = [];
            }

            if (Flags.Contains(name) && (name != OptionNames.Reuse || i + 1 == args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal)))
            {
                values.Add("true");
            }
            else if (i + 1 < args.Length)
            {
                values.Add(args[++i]);
            }
            else
            {
                throw new UsageException($"The option --{name} expects a value.");
            }
        }

        return result;
    }

    public string? Positional(int index)
    {
        _usedPositional = Math.Max(_usedPositional, index + 1);
        return index < _positional.Count ? _positional[index] : null;
    }

    public IReadOnlyList<string> Many(string name)
    {
        _used.Add(name);
        return _options.TryGetValue(name, out var values) ? values : [];
    }

    public string? Single(string name)
    {
        var values = Many(name);
        return values.Count switch
        {
            0 => null,
            1 => values[0],
            _ => throw new UsageException($"The option --{name} may be given only once."),
        };
    }

    public string Required(string name) => Single(name) ?? throw new UsageException($"The option --{name} is missing.");

    /// <summary>
    /// The values of an option that names files or directories. An empty one is refused here, where the option is known: the runtime
    /// would throw an exception that names only a parameter of its own.
    /// </summary>
    public IReadOnlyList<string> Paths(string name)
        => Many(name).Any(IsBlank) ? throw new UsageException($"The option --{name} expects a path.") : Many(name);

    /// <summary>The one path of an option, or null without the option.</summary>
    public string? SinglePath(string name) => Paths(name).Count == 0 ? null : Single(name);

    public string RequiredPath(string name) => SinglePath(name) ?? Required(name);

    /// <summary>Whether a text names no path on any system. For Windows spaces alone are no path either.</summary>
    internal static bool IsBlank(string path) => path.AsSpan().Trim(' ').IsEmpty;

    public bool Flag(string name) => Many(name).Count > 0;

    public Dictionary<string, string> Pairs(string name)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var value in Many(name))
        {
            var split = value.IndexOf('=');
            if (split <= 0 || IsBlank(value[(split + 1)..]) || !result.TryAdd(value[..split], Path.GetFullPath(value[(split + 1)..])))
            {
                throw new UsageException($"--{name} expects <Name>=<path>, once per name: '{value}'.");
            }
        }

        return result;
    }

    public void RejectUnused()
    {
        var unknown = _options.Keys.Where(k => !_used.Contains(k)).ToList();
        if (unknown.Count > 0)
        {
            throw new UsageException("Unknown option: --" + string.Join(", --", unknown));
        }

        if (_positional.Count > _usedPositional)
        {
            throw new UsageException($"Unexpected argument: '{_positional[_usedPositional]}'.");
        }
    }
}
