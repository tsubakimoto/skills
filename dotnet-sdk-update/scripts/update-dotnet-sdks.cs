#!/usr/bin/env dotnet
#:property PublishAot=false

using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

Console.OutputEncoding = Encoding.UTF8;
Console.InputEncoding = Encoding.UTF8;

if (args.Any(arg => arg is "--help" or "-h"))
{
    PrintUsage();
    return 0;
}

if (args.Any(arg => arg != "--dry-run"))
{
    Console.Error.WriteLine("Error: Unsupported argument. Use --dry-run or no arguments.");
    PrintUsage();
    return 1;
}

var dryRun = args.Contains("--dry-run", StringComparer.Ordinal);

try
{
    return await SdkUpdater.RunAsync(dryRun);
}
catch (Exception ex)
{
    Console.Error.WriteLine($"Error: {ex.Message}");
    return 1;
}

static void PrintUsage()
{
    Console.WriteLine("Usage: dotnet run --file scripts\\update-dotnet-sdks.cs -- [--dry-run]");
    Console.WriteLine();
    Console.WriteLine("  --dry-run  Show Winget commands without updating SDK packages.");
}

static class SdkUpdater
{
    private const int NoApplicableUpgrade = unchecked((int)0x8A15002B);

    public static async Task<int> RunAsync(bool dryRun)
    {
        EnsureWindows();
        EnsureCommandsExist("pwsh", "dotnet", "winget");

        var sourceArguments = new[] { "source", "update", "--disable-interactivity" };
        if (dryRun)
        {
            PrintCommand("[DRY-RUN]", "winget", sourceArguments);
        }
        else
        {
            var sourceResult = await RunCommandAsync("winget", sourceArguments);
            if (sourceResult.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Winget source update failed with exit code {FormatExitCode(sourceResult.ExitCode)}.");
            }
        }

        var listResult = await RunCommandAsync("dotnet", ["--list-sdks"]);
        if (listResult.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"dotnet --list-sdks failed with exit code {FormatExitCode(listResult.ExitCode)}.");
        }

        var installedVersions = ParseInstalledVersions(listResult.StandardOutput);
        if (installedVersions.Count == 0)
        {
            throw new InvalidOperationException("No installed .NET SDK versions were found.");
        }

        var packageIds = installedVersions
            .Select(GetPackageId)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        Console.WriteLine();
        Console.WriteLine($"Installed SDK versions ({installedVersions.Count}):");
        foreach (var version in installedVersions)
        {
            Console.WriteLine($"  {version}");
        }

        Console.WriteLine();
        Console.WriteLine($"Winget packages ({packageIds.Length}):");
        foreach (var packageId in packageIds)
        {
            Console.WriteLine($"  {packageId}");
        }

        var failures = 0;
        foreach (var packageId in packageIds)
        {
            var upgradeArguments = new[]
            {
                "upgrade",
                "--id", packageId,
                "--exact",
                "--silent",
                "--disable-interactivity",
                "--accept-package-agreements",
                "--accept-source-agreements"
            };

            if (dryRun)
            {
                PrintCommand("[DRY-RUN]", "winget", upgradeArguments);
                continue;
            }

            var upgradeResult = await RunCommandAsync("winget", upgradeArguments);
            if (upgradeResult.ExitCode == 0)
            {
                Console.WriteLine($"Updated: {packageId}");
                continue;
            }

            if (upgradeResult.ExitCode == NoApplicableUpgrade)
            {
                Console.WriteLine($"Already current: {packageId}");
                continue;
            }

            failures++;
            Console.Error.WriteLine(
                $"Failed: {packageId} (exit code {FormatExitCode(upgradeResult.ExitCode)})");
        }

        return failures == 0 ? 0 : 1;
    }

    private static void EnsureWindows()
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new InvalidOperationException("This skill supports Windows only.");
        }
    }

    private static void EnsureCommandsExist(params string[] commands)
    {
        var missing = commands.Where(command => FindCommand(command) is null).ToArray();
        if (missing.Length > 0)
        {
            throw new InvalidOperationException(
                $"Required command(s) were not found on PATH: {string.Join(", ", missing)}.");
        }
    }

    private static string? FindCommand(string command)
    {
        var extensions = new[] { ".exe", ".cmd", ".bat", ".com", string.Empty };
        foreach (var path in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
                     .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            foreach (var extension in extensions)
            {
                var candidate = Path.Combine(path, command + extension);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    private static List<string> ParseInstalledVersions(string output)
    {
        var pattern = new Regex(
            @"^(?<version>\d+\.\d+\.\d+(?:[-.][0-9A-Za-z]+)*)\s+\[.+\]\s*$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        return output
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => pattern.Match(line))
            .Where(match => match.Success)
            .Select(match => match.Groups["version"].Value)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string GetPackageId(string version)
    {
        if (version.Contains('-', StringComparison.Ordinal))
        {
            return "Microsoft.DotNet.SDK.Preview";
        }

        var separatorIndex = version.IndexOf('.', StringComparison.Ordinal);
        if (separatorIndex <= 0 ||
            !int.TryParse(version.AsSpan(0, separatorIndex), out var major))
        {
            throw new InvalidOperationException($"Cannot parse SDK version '{version}'.");
        }

        if (major == 3 && version.StartsWith("3.1.", StringComparison.Ordinal))
        {
            return "Microsoft.DotNet.SDK.3_1";
        }

        if (major >= 5)
        {
            return $"Microsoft.DotNet.SDK.{major}";
        }

        throw new InvalidOperationException(
            $"No supported Winget package ID is known for installed SDK version '{version}'.");
    }

    private static async Task<CommandResult> RunCommandAsync(
        string executable,
        IReadOnlyCollection<string> arguments)
    {
        PrintCommand("[RUN]", executable, arguments);

        var startInfo = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Could not start '{executable}'.");

        var standardOutputTask = process.StandardOutput.ReadToEndAsync();
        var standardErrorTask = process.StandardError.ReadToEndAsync();

        var output = await standardOutputTask;
        var error = await standardErrorTask;
        await process.WaitForExitAsync();

        if (!string.IsNullOrWhiteSpace(output))
        {
            Console.WriteLine(output.TrimEnd());
        }

        if (!string.IsNullOrWhiteSpace(error))
        {
            Console.Error.WriteLine(error.TrimEnd());
        }

        return new CommandResult(process.ExitCode, output, error);
    }

    private static void PrintCommand(
        string prefix,
        string executable,
        IReadOnlyCollection<string> arguments)
    {
        Console.WriteLine(
            $"{prefix} {executable} {string.Join(' ', arguments.Select(QuoteArgument))}");
    }

    private static string QuoteArgument(string argument) =>
        argument.Any(char.IsWhiteSpace)
            ? $"\"{argument.Replace("\"", "\\\"", StringComparison.Ordinal)}\""
            : argument;

    private static string FormatExitCode(int exitCode) =>
        $"{exitCode} (0x{unchecked((uint)exitCode):X8})";
}

sealed record CommandResult(int ExitCode, string StandardOutput, string StandardError);
