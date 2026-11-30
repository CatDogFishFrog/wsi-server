using Wsi.Api;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;

if (args.Contains("--healthcheck"))
    return await WsiHost.HealthCheckAsync();

try
{
    WebApplicationBuilder startupBuilder = WebApplication.CreateBuilder(args);
    WsiHost.LoadOptions(startupBuilder.Configuration);
    try
    {
        await WsiHost.WaitForDatabaseAsync(startupBuilder.Configuration, message =>
            Console.Error.WriteLine("WARN: " + message));
    }
    catch (DatabaseUnavailableException ex)
    {
        Console.Error.WriteLine("ERROR: " + ex.Message);
        return 70;
    }

    WebApplication app = WsiHost.Build(args);
    PrintStartupBanner(app);
    await app.RunAsync();
    return 0;
}
catch (ConfigurationException ex)
{
    foreach (string error in ex.Errors)
        Console.Error.WriteLine("ERROR: " + error);
    return 78;
}

static void PrintStartupBanner(WebApplication app)
{
    const int contentWidth = 74;

    string VersionOf(string assemblyName)
    {
        Assembly assembly = Assembly.Load(assemblyName);
        string? informationalVersion = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        return informationalVersion?.Split('+')[0] ?? assembly.GetName().Version?.ToString() ?? "unknown";
    }

    Assembly entryAssembly = Assembly.GetEntryAssembly()!;
    string version = entryAssembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? entryAssembly.GetName().Version?.ToString()
        ?? "unknown";
    (string Name, string Version)[] packages = PackageVersions(entryAssembly);

    void WriteBorder()
    {
        Console.WriteLine($"  +{new string('-', contentWidth + 2)}+");
    }

    void WriteRow(string text)
    {
        while (text.Length > contentWidth)
        {
            int split = text.LastIndexOf(' ', contentWidth);
            if (split <= 0) split = contentWidth;
            Console.WriteLine($"  | {text[..split].PadRight(contentWidth)} |");
            text = text[split..].TrimStart();
        }
        Console.WriteLine($"  | {text.PadRight(contentWidth)} |");
    }

    void WriteLabelValue(string label, string value) => WriteRow($"  {label.PadRight(12)} : {value}");

    Console.WriteLine();
    WriteBorder();
    const string title = "WORKSHOP INVENTORY SERVER";
    WriteRow($"{new string(' ', (contentWidth - title.Length) / 2)}{title}");
    WriteBorder();
    WriteLabelValue("BUILD", version);
    WriteLabelValue("SERVER API", WsiHost.ServerApiVersion);
    WriteLabelValue("RUNTIME", RuntimeInformation.FrameworkDescription);
    WriteLabelValue("PLATFORM", $"{RuntimeInformation.OSDescription} / {RuntimeInformation.ProcessArchitecture}");
    WriteLabelValue("ENVIRONMENT", app.Environment.EnvironmentName);
    WriteLabelValue("TIME ZONE", TimeZoneInfo.Local.Id);
    WriteLabelValue("STARTED UTC", DateTimeOffset.UtcNow.ToString("yyyy-MM-dd HH:mm:ss 'UTC'"));

    WriteBorder();
    WriteRow("APPLICATION MODULES");
    (string Name, string Version)[] modules =
    [
        ("Wsi.Api", VersionOf("Wsi.Api")),
        ("Wsi.Application", VersionOf("Wsi.Application")),
        ("Wsi.Domain", VersionOf("Wsi.Domain")),
        ("Wsi.Infrastructure", VersionOf("Wsi.Infrastructure")),
    ];
    for (int i = 0; i < modules.Length; i += 2)
        WriteRow($"  {modules[i].Name,-19} {modules[i].Version,-8}  {modules[i + 1].Name,-19} {modules[i + 1].Version}");

    WriteBorder();
    WriteRow($"NUGET PACKAGES ({packages.Length})");
    int packageNameWidth = packages.Length == 0 ? 0 : packages.Max(package => package.Name.Length);
    foreach ((string name, string packageVersion) in packages)
        WriteRow($"  {name.PadRight(packageNameWidth)}  {packageVersion}");
    WriteBorder();
    Console.WriteLine();
}

static (string Name, string Version)[] PackageVersions(Assembly entryAssembly)
{
    string depsPath = Path.Combine(AppContext.BaseDirectory, $"{entryAssembly.GetName().Name}.deps.json");
    if (!File.Exists(depsPath))
        return [("Package metadata", "unavailable (deps.json missing)")];

    try
    {
        using JsonDocument deps = JsonDocument.Parse(File.ReadAllText(depsPath));
        return deps.RootElement.GetProperty("libraries")
            .EnumerateObject()
            .Where(library => library.Value.TryGetProperty("type", out JsonElement type) && type.GetString() == "package")
            .Select(library =>
            {
                int separator = library.Name.LastIndexOf('/');
                return separator > 0
                    ? (library.Name[..separator], library.Name[(separator + 1)..])
                    : (library.Name, "unknown");
            })
            .OrderBy(package => package.Item1, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }
    catch (Exception ex) when (ex is IOException or JsonException or KeyNotFoundException or InvalidOperationException)
    {
        return [("Package metadata", $"unavailable ({ex.GetType().Name})")];
    }
}
