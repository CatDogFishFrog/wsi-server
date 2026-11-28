using Wsi.Api;

if (args.Contains("--healthcheck"))
    return await WsiHost.HealthCheckAsync();

try
{
    WebApplication app = WsiHost.Build(args);
    await app.RunAsync();
    return 0;
}
catch (InvalidOperationException ex) when (ex.Message.Contains("APP_PASSWORD", StringComparison.Ordinal))
{
    Console.Error.WriteLine("ERROR: " + ex.Message);
    return 78;
}
