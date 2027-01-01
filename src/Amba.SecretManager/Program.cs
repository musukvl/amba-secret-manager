using Amba.SecretManager.Commands;
using Amba.SecretManager.SecretStorage;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Amba.SecretManager;

internal static class Program
{
    private static int Main(string[] args)
    {
        try
        {
            var configuration = new StorageConfiguration(Environment.GetEnvironmentVariable("AMBA_SM_HOME"));
            return Run(args, new DirectoryInfo(Environment.CurrentDirectory), configuration, AnsiConsole.Console);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    internal static int Run(string[] args, DirectoryInfo directory, StorageConfiguration configuration, IAnsiConsole console, IProfileStorage? storage = null)
    {
        if (args.Contains("--"))
        {
            console.MarkupLine("[red]Unexpected '--'. Pass the profile name directly after the command.[/]");
            return 1;
        }

        IProfileStorage? ownedStorage = null;
        SecretStorageService OpenStorage(string? provider) => new(storage ?? (ownedStorage = configuration.Open(provider)));

        var app = new CommandApp();

        app.Configure(config =>
        {
            config.SetApplicationName("amba-sm");
            config.UseStrictParsing();
            config.ConfigureConsole(console);
            if (args.FirstOrDefault() is "get" or "set")
            {
                config.SetExceptionHandler((exception, _) =>
                {
                    var error = console == AnsiConsole.Console ? Console.Error : console.Profile.Out.Writer;
                    error.WriteLine(exception is CommandParseException
                        ? $"Expected 'amba-sm {args[0]} profile/path.env:KEY'. See --help."
                        : exception.Message);
                    return 1;
                });
            }
            config.Settings.Registrar.RegisterInstance(directory);
            config.Settings.Registrar.RegisterInstance(configuration);
            config.Settings.Registrar.RegisterInstance<Func<string?, SecretStorageService>>(OpenStorage);

            config.AddCommand<InitCommand>("init")
                  .WithDescription("Choose the default storage provider");

            config.AddCommand<ConfigCommand>("config")
                  .WithDescription("Read or set storage.provider");

            config.AddCommand<BackupCommand>("backup")
                  .WithDescription("Back up all profiles from the selected provider");

            config.AddCommand<ConvertCommand>("convert")
                  .WithDescription("Copy all profiles between storage providers");

            config.AddCommand<CreateCommand>("create")
                  .WithDescription("Create an empty profile without scanning the current directory");

            config.AddCommand<DiffCommand>("diff")
                  .WithDescription("Preview changes from the stored profile to local files before save");

            config.AddCommand<LsCommand>("ls")
                  .WithDescription("List profiles, directory entries or env keys without values");

            config.AddCommand<GetCommand>("get")
                  .WithDescription("Print a stored env value");

            config.AddCommand<SetCommand>("set")
                  .WithDescription("Set an env value, creating the profile and file if needed");

            config.AddCommand<SaveCommand>("save")
                  .WithDescription("Save secret files to a profile");

            config.AddCommand<LoadCommand>("load")
                  .WithDescription("Load secret files from a profile");

            config.AddCommand<TreeCommand>("tree")
                  .WithDescription("Show the saved file tree and size without revealing secret values");
        });

        try
        {
            return app.Run(args);
        }
        finally
        {
            (ownedStorage as IDisposable)?.Dispose();
        }
    }
}
