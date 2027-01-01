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
            return Run(args, new DirectoryInfo(Environment.CurrentDirectory), new SecretStorageService(), AnsiConsole.Console);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    internal static int Run(string[] args, DirectoryInfo directory, SecretStorageService storage, IAnsiConsole console)
    {
        if (args.Contains("--"))
        {
            console.MarkupLine("[red]Unexpected '--'. Pass the profile name directly after the command.[/]");
            return 1;
        }

        var app = new CommandApp();

        app.Configure(config =>
        {
            config.SetApplicationName("amba-sm");
            config.UseStrictParsing();
            config.ConfigureConsole(console);
            config.Settings.Registrar.RegisterInstance(directory);
            config.Settings.Registrar.RegisterInstance(storage);

            config.AddCommand<SaveCommand>("save")
                  .WithDescription("Save secret files to a profile");

            config.AddCommand<LoadCommand>("load")
                  .WithDescription("Load secret files from a profile");

            config.AddCommand<ListCommand>("list")
                  .WithDescription("List all saved profiles");
        });

        return app.Run(args);
    }
}
