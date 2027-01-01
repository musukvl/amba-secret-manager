using System.ComponentModel;
using Amba.SecretManager.SecretStorage;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Amba.SecretManager.Commands;

sealed class TreeSettings : ProviderSettings
{
    [Description("Profile name. Omit to show every profile in the selected store.")]
    [CommandArgument(0, "[profile-name]")]
    public string? ProfileName { get; init; }
}

sealed class TreeCommand(Func<string?, SecretStorageService> openStorage, IAnsiConsole console)
    : Command<TreeSettings>
{
    public override int Execute(CommandContext context, TreeSettings settings, CancellationToken cancellationToken)
    {
        var service = openStorage(settings.Provider);
        if (settings.ProfileName is { } profile)
        {
            if (!service.ProfileExists(profile))
            {
                console.MarkupLine("[red]Profile not found[/]");
                return 1;
            }
            PrintTree(service, profile);
            return 0;
        }

        var profiles = service.ListProfiles().ToArray();
        if (profiles.Length == 0)
            console.WriteLine("No profiles saved.");
        foreach (var name in profiles)
            PrintTree(service, name);
        return 0;
    }

    private void PrintTree(SecretStorageService service, string profile)
    {
        var files = service.Describe(profile);
        var tree = new Tree(new Text(profile));
        var folders = new Dictionary<string, IHasTreeNodes>(StringComparer.Ordinal);
        foreach (var path in files.Select(f => f.RelativePath.Replace(Path.DirectorySeparatorChar, '/'))
                                  .Order(StringComparer.Ordinal))
        {
            IHasTreeNodes parent = tree;
            var start = 0;
            int end;
            while ((end = path.IndexOf('/', start)) >= 0)
            {
                var prefix = path[..end];
                if (!folders.TryGetValue(prefix, out var folder))
                    folders[prefix] = folder = parent.AddNode(new Text(Display(path[start..end]) + "/"));
                parent = folder;
                start = end + 1;
            }
            parent.AddNode(new Text(Display(path[start..])));
        }

        console.Write(tree);
        var size = files.Sum(f => f.Length);
        console.WriteLine($"{files.Count} {(files.Count == 1 ? "file" : "files")} · {size} {(size == 1 ? "byte" : "bytes")}");
    }

    private static string Display(string name) =>
        new(name.Select(c => char.IsControl(c) ? '�' : c).ToArray());
}
