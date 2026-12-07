namespace OpenDeviceToolkit.Setup;

/// <summary>Thrown for a malformed setup command line; reported with exit code 2.</summary>
public sealed class SetupUsageException : Exception
{
    public SetupUsageException(string message) : base(message) { }
}

/// <summary>
/// Command-line options for the installer. Every option also works when the
/// setup program is run with no arguments: it then walks through the same steps
/// interactively, with sensible defaults.
/// </summary>
public sealed class SetupOptions
{
    public bool Silent { get; private set; }
    public bool AssumeYes { get; private set; }
    public bool Uninstall { get; private set; }
    public bool Purge { get; private set; }
    public bool NoModel { get; private set; }
    public bool NoPath { get; private set; }
    public bool NoShortcuts { get; private set; }
    public bool Launch { get; private set; }
    public bool Help { get; private set; }
    public bool Version { get; private set; }
    public string? Directory { get; private set; }
    public string? Source { get; private set; }
    public string? Model { get; private set; }

    public static SetupOptions Parse(IReadOnlyList<string> args)
    {
        var options = new SetupOptions();

        for (var i = 0; i < args.Count; i++)
        {
            var argument = args[i];
            string? inlineValue = null;

            if (argument.StartsWith("--", StringComparison.Ordinal))
            {
                var equals = argument.IndexOf('=');
                if (equals > 2)
                {
                    inlineValue = argument[(equals + 1)..];
                    argument = argument[..equals];
                }
            }

            string Value()
            {
                if (inlineValue is not null)
                    return inlineValue;

                if (i + 1 >= args.Count || args[i + 1].StartsWith("--", StringComparison.Ordinal))
                    throw new SetupUsageException($"{argument} needs a value.");

                return args[++i];
            }

            switch (argument.ToLowerInvariant())
            {
                case "--silent":
                case "-s":
                    options.Silent = true;
                    break;
                case "--yes":
                case "-y":
                    options.AssumeYes = true;
                    break;
                case "--uninstall":
                    options.Uninstall = true;
                    break;
                case "--purge":
                    options.Purge = true;
                    break;
                case "--no-model":
                    options.NoModel = true;
                    break;
                case "--no-path":
                    options.NoPath = true;
                    break;
                case "--no-shortcuts":
                    options.NoShortcuts = true;
                    break;
                case "--launch":
                    options.Launch = true;
                    break;
                case "--dir":
                case "--install-dir":
                    options.Directory = Value();
                    break;
                case "--source":
                    options.Source = Value();
                    break;
                case "--model":
                    options.Model = Value();
                    break;
                case "--help":
                case "-h":
                case "/?":
                    options.Help = true;
                    break;
                case "--version":
                    options.Version = true;
                    break;
                default:
                    throw new SetupUsageException($"Unknown option: {argument}");
            }
        }

        return options;
    }

    public const string Usage =
        """
        Open Device Toolkit - guided installer

        Usage:
          OpenDeviceToolkitSetup [options]

        With no options this walks through the installation with prompts.

        Options:
          --silent, -s          No prompts; use the defaults
          --yes, -y             Accept the confirmation prompts
          --dir DIR             Install to DIR
          --source PATH         Use this payload.zip or payload directory
                                (normally the payload is built into this file)
          --model ID            Speech model to download (default: tiny.en)
          --no-model            Skip the speech-model download
          --no-path             Do not change PATH or create a bin link
          --no-shortcuts        Do not create Start Menu / desktop entries
          --launch              Start the GUI after installing (Windows)
          --uninstall           Remove the program files
          --purge               With --uninstall, also delete config and workspace
          --version             Print the setup version
          --help, -h            Show this help

        Examples:
          OpenDeviceToolkitSetup
          OpenDeviceToolkitSetup --silent --dir /opt/odt --no-model
          OpenDeviceToolkitSetup --uninstall
        """;
}
