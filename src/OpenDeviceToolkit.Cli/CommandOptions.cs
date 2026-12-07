namespace OpenDeviceToolkit.Cli;

/// <summary>
/// Minimal option parser: supports positional arguments plus
/// <c>--flag</c>, <c>--name value</c> and <c>--name=value</c>.
/// </summary>
internal sealed class CommandOptions
{
    private readonly List<string> _positional = new();
    private readonly Dictionary<string, string?> _options = new(StringComparer.OrdinalIgnoreCase);

    public CommandOptions(IEnumerable<string> args)
    {
        var list = args.ToList();
        for (var i = 0; i < list.Count; i++)
        {
            var arg = list[i];
            if (arg.StartsWith("--", StringComparison.Ordinal))
            {
                var body = arg[2..];
                var equals = body.IndexOf('=');
                if (equals > 0)
                {
                    _options[body[..equals]] = body[(equals + 1)..];
                    continue;
                }

                // A following token that is not itself an option becomes the value.
                if (i + 1 < list.Count && !list[i + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    _options[body] = list[++i];
                    continue;
                }

                _options[body] = null;
                continue;
            }

            _positional.Add(arg);
        }
    }

    public IReadOnlyList<string> Positional => _positional;

    public bool Has(string name) => _options.ContainsKey(name);

    public string? Get(string name) => _options.TryGetValue(name, out var value) ? value : null;

    public string? Get(string name, string? fallback) => Get(name) ?? fallback;

    /// <summary>Returns the value of a flag, or throws a usage error when it is missing.</summary>
    public string Require(string name)
    {
        var value = Get(name);
        if (string.IsNullOrWhiteSpace(value))
            throw new UsageException($"--{name} requires a value.");
        return value;
    }

    /// <summary>Options that were supplied but are not in the allowed set.</summary>
    public IReadOnlyList<string> Unknown(IEnumerable<string> allowed) =>
        _options.Keys.Where(k => !allowed.Contains(k, StringComparer.OrdinalIgnoreCase)).ToList();
}

/// <summary>Thrown for malformed command lines; reported with exit code 2.</summary>
internal sealed class UsageException : Exception
{
    public UsageException(string message) : base(message) { }
}
