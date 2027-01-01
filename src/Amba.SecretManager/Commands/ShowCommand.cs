using Amba.SecretManager.SecretStorage;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Amba.SecretManager.Commands;

sealed class ShowCommand(SecretStorageService service, DirectoryInfo directory, IAnsiConsole console)
    : Command<ProfileSettings>
{
    public override int Execute(CommandContext context, ProfileSettings settings, CancellationToken cancellationToken)
    {
        var profile = settings.ProfileName ?? directory.Name;
        if (!service.ProfileExists(profile))
        {
            console.MarkupLine("[red]Profile not found[/]");
            return 1;
        }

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
        return 0;
    }

    private static string Display(string name) =>
        new(name.Select(c => char.IsControl(c) ? '�' : c).ToArray());
}
