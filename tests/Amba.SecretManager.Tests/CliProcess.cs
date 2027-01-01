using System.Diagnostics;
using Amba.SecretManager.SecretStorage;

namespace Amba.SecretManager.Tests;

internal static class CliProcess
{
    public static async Task<(int ExitCode, string Output)> Run(DirectoryInfo project, string command, string? configuredHome,
        string home, string? provider = null, string[]? args = null, string? password = null, string? input = null)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            ArgumentList = { typeof(SecretStorageService).Assembly.Location, command },
            WorkingDirectory = project.FullName,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        foreach (var arg in args ?? [])
            start.ArgumentList.Add(arg);
        start.Environment["HOME"] = home;
        start.Environment.Remove("SM_PASSWORD");
        if (password != null)
            start.Environment["SM_PASSWORD"] = password;
        start.Environment.Remove("SM_PROVIDER");
        if (provider != null)
            start.Environment["SM_PROVIDER"] = provider;
        if (configuredHome is null)
            start.Environment.Remove("AMBA_SM_HOME");
        else
            start.Environment["AMBA_SM_HOME"] = configuredHome;

        using var process = Process.Start(start)!;
        if (input is not null)
            await process.StandardInput.WriteAsync(input);
        process.StandardInput.Close();
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, await stdout + await stderr);
    }
}
