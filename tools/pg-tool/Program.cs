using System.Diagnostics;

string tool = Path.GetFileNameWithoutExtension(Environment.ProcessPath!);
string? compose = FindCompose();
if (compose is null)
{
    Console.Error.WriteLine("Docker test compose not found.");
    return 78;
}

try
{
    if (tool.Equals("pg_dump", StringComparison.OrdinalIgnoreCase))
        return await RunPgDumpAsync(compose, args);
    if (tool.Equals("pg_restore", StringComparison.OrdinalIgnoreCase))
        return await RunPgRestoreAsync(compose, args);

    Console.Error.WriteLine($"Unknown PostgreSQL tool launcher: {tool}");
    return 78;
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex.Message);
    return 78;
}

static string? FindCompose()
{
    DirectoryInfo? dir = new(Directory.GetCurrentDirectory());
    while (dir is not null)
    {
        string candidate = Path.Combine(dir.FullName, "tests", "compose.tests.yaml");
        if (File.Exists(candidate)) return candidate;
        dir = dir.Parent;
    }
    return null;
}

static string ArgumentValue(string[] args, string flag)
{
    int index = Array.FindIndex(args, arg => arg.Equals(flag, StringComparison.OrdinalIgnoreCase));
    return index >= 0 && index + 1 < args.Length ? args[index + 1] : "postgres";
}

static async Task<int> RunPgDumpAsync(string compose, string[] args)
{
    if (args.Length == 1 && args[0] == "--version")
        return await RunDockerAsync(compose, ["exec", "-T", "postgres", "pg_dump", "--version"]);

    string database = ArgumentValue(args, "-d");
    int outputIndex = Array.FindIndex(args, arg => arg == "-f");
    string? output = outputIndex >= 0 && outputIndex + 1 < args.Length ? args[outputIndex + 1] : null;

    ProcessStartInfo psi = Docker(compose, ["exec", "-T", "postgres", "pg_dump", "--format=custom", "--no-owner", "-U", "postgres", "-d", database]);
    psi.RedirectStandardOutput = true;
    psi.RedirectStandardError = true;
    using Process process = Process.Start(psi) ?? throw new InvalidOperationException("Could not start Docker pg_dump wrapper.");
    Task<string> stderr = process.StandardError.ReadToEndAsync();
    if (output is not null)
    {
        await using FileStream file = File.Create(output);
        await process.StandardOutput.BaseStream.CopyToAsync(file);
    }
    else
    {
        Console.Out.Write(await process.StandardOutput.ReadToEndAsync());
    }
    await process.WaitForExitAsync();
    string error = await stderr;
    if (!string.IsNullOrWhiteSpace(error)) await Console.Error.WriteLineAsync(error);
    return process.ExitCode;
}

static async Task<int> RunPgRestoreAsync(string compose, string[] args)
{
    if (args.Length == 1 && args[0] == "--version")
        return await RunDockerAsync(compose, ["exec", "-T", "postgres", "pg_restore", "--version"]);

    string? dump = args.LastOrDefault(arg => arg.EndsWith(".dump", StringComparison.OrdinalIgnoreCase));
    if (dump is null || !File.Exists(dump))
    {
        Console.Error.WriteLine("pg_restore wrapper requires an existing .dump file.");
        return 78;
    }

    string containerDump = $"/tmp/wsi-{Guid.NewGuid():N}.dump";
    int copy = await RunDockerAsync(compose, ["cp", dump, $"postgres:{containerDump}"]);
    if (copy != 0) return copy;

    string[] dockerArgs;
    if (args.Contains("--list"))
    {
        dockerArgs = ["exec", "-T", "postgres", "pg_restore", "--list", containerDump];
    }
    else
    {
        string database = ArgumentValue(args, "-d");
        dockerArgs = ["exec", "-T", "postgres", "pg_restore", "-d", database, containerDump];
    }

    int result = await RunDockerAsync(compose, dockerArgs);
    await RunDockerAsync(compose, ["exec", "-T", "postgres", "rm", "-f", containerDump]);
    return result;
}

static ProcessStartInfo Docker(string compose, IEnumerable<string> arguments)
{
    ProcessStartInfo psi = new("docker") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
    psi.ArgumentList.Add("compose");
    psi.ArgumentList.Add("-f");
    psi.ArgumentList.Add(compose);
    foreach (string argument in arguments) psi.ArgumentList.Add(argument);
    return psi;
}

static async Task<int> RunDockerAsync(string compose, IEnumerable<string> arguments)
{
    ProcessStartInfo psi = Docker(compose, arguments);
    using Process process = Process.Start(psi) ?? throw new InvalidOperationException("Could not start Docker.");
    Task<string> stdout = process.StandardOutput.ReadToEndAsync();
    Task<string> stderr = process.StandardError.ReadToEndAsync();
    await process.WaitForExitAsync();
    string outText = await stdout;
    string errText = await stderr;
    if (!string.IsNullOrWhiteSpace(outText)) await Console.Out.WriteAsync(outText);
    if (!string.IsNullOrWhiteSpace(errText)) await Console.Error.WriteAsync(errText);
    return process.ExitCode;
}
