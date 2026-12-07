namespace OpenDeviceToolkit.Setup;

internal static class Program
{
    private static int Main(string[] args)
    {
        SetupOptions options;
        try
        {
            options = SetupOptions.Parse(args);
        }
        catch (SetupUsageException ex)
        {
            Console.Error.WriteLine(ex.Message);
            Console.Error.WriteLine();
            Console.WriteLine(SetupOptions.Usage);
            return 2;
        }

        if (options.Help)
        {
            Console.WriteLine(SetupOptions.Usage);
            return 0;
        }

        if (options.Version)
        {
            Console.WriteLine("OpenDeviceToolkitSetup " + Installer.Version);
            return 0;
        }

        try
        {
            return options.Uninstall ? Installer.Uninstall(options) : Installer.Install(options);
        }
        catch (PlatformNotSupportedException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("Setup failed: " + ex.Message);
            Console.Error.WriteLine("(" + ex.GetType().Name + ")");
            return 1;
        }
    }
}
