using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using Wsi.Application;
using Wsi.Application.Search;
using Wsi.Infrastructure.Pdf;

namespace Wsi.Infrastructure;

public static class ServiceRegistration
{
    /// <summary>Composition root for application and infrastructure services.</summary>
    public static IServiceCollection AddWsi(this IServiceCollection s, WsiOptions options, string connectionString)
    {
        s.AddSingleton(options);
        s.AddSingleton<InstanceInfo>();
        s.AddSingleton<IClock, SystemClock>();
        s.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));
        s.AddSingleton<IStore, PgStore>();

        s.AddSingleton<EntityWriter>();
        foreach (EntityRules rules in new EntityRules[]
        {
            new CategoryRules(), new AttributeDefRules(), new UomRules(), new TagRules(), new ItemRules(), new InstanceRules(),
            new LocationRules(), new ProjectRules(), new ProjectLineRules(), new PurchaseLineRules(), new AttachmentRules(),
            new SavedViewRules(), new ReadOnlyRules(Domain.EntityTypes.Dimension), new ReadOnlyRules(Domain.EntityTypes.MeasureUnit),
            new ReadOnlyRules(Domain.EntityTypes.StockEntry), new ReadOnlyRules(Domain.EntityTypes.StockOperation),
        })
            s.AddSingleton(rules);
        s.AddSingleton<RulesRegistry>();
        s.AddSingleton<UpsertCommand>();
        s.AddSingleton<TrashCommands>();
        s.AddSingleton<StockCommand>();
        s.AddSingleton<PurchaseReceiveCommand>();
        s.AddSingleton<PushService>();
        s.AddSingleton<SyncService>();
        s.AddSingleton<HistoryService>();
        s.AddSingleton<TrashService>();
        s.AddSingleton<AttachmentService>();
        s.AddSingleton<SeedService>();
        s.AddSingleton<ExportService>();
        s.AddSingleton<LabelService>();
        s.AddSingleton<ILabelRenderer, LabelPdfRenderer>();
        s.AddSingleton<CatalogModel>();
        s.AddSingleton<SearchService>();

        s.AddSingleton<FileStorage>();
        s.AddSingleton<IFileStorage>(p => p.GetRequiredService<FileStorage>());
        s.AddSingleton<IBlobGc, BlobGc>();
        s.AddSingleton<FileImportStore>();
        s.AddSingleton<IImportStore>(p => p.GetRequiredService<FileImportStore>());
        s.AddSingleton<ITokenStore, PgTokenStore>();
        s.AddSingleton<SharedPasswordAuthenticator>(p =>
        {
            ILogger<SharedPasswordAuthenticator> logger = p.GetRequiredService<ILogger<SharedPasswordAuthenticator>>();
            return new SharedPasswordAuthenticator(
                p.GetRequiredService<ITokenStore>(),
                p.GetRequiredService<WsiOptions>(),
                p.GetRequiredService<IClock>(),
                capacity => logger.LogWarning("Login rate limiter reached its tracked IP capacity of {Capacity}", capacity));
        });
        s.AddSingleton<IAuthenticator>(p => p.GetRequiredService<SharedPasswordAuthenticator>());
        s.AddSingleton<IStatusProvider, PgStatusProvider>();
        s.AddSingleton<PgBackupCatalog>();
        s.AddSingleton<IJobQueue, PgJobQueue>();
        s.AddSingleton<MigrationRunner>();
        s.AddSingleton<EpochFile>();
        s.AddSingleton<InstanceBootstrap>();

        s.AddSingleton<ImportService>();
        s.AddSingleton<IJobHandler>(p => p.GetRequiredService<ImportService>());
        s.AddSingleton<NetVipsImageProcessor>();
        s.AddSingleton<IImageProcessor>(p => p.GetRequiredService<NetVipsImageProcessor>());
        s.AddSingleton<IJobHandler, AttachmentProcessingHandler>();
        s.AddSingleton<IJobHandler>(p => new BackupHandler(p.GetRequiredService<NpgsqlDataSource>(), connectionString,
            p.GetRequiredService<WsiOptions>(), p.GetRequiredService<ILogger<BackupHandler>>()));

        s.AddSingleton<OutboxDispatcher>();
        s.AddSingleton<IPostCommitHook>(p => p.GetRequiredService<OutboxDispatcher>());
        s.AddSingleton<SseHub>();
        s.AddSingleton<IEventSubscriber>(p => p.GetRequiredService<SseHub>());
        s.AddSingleton<IEventSubscriber, CatalogSubscriber>();
        s.AddSingleton<IEventSubscriber, AttachmentProcessingSubscriber>();

        // Order matters: the startup service must finish migrations and seeding before the workers start.
        s.AddHostedService<StartupService>();
        s.AddHostedService<ImageToolchainCheck>();
        s.AddHostedService<EpochWatermarkService>();
        s.AddHostedService<OutboxWorker>();
        s.AddHostedService<JobRunner>();
        s.AddHostedService<MaintenanceService>();
        return s;
    }
}

/// <summary>Runs migrations, creates instance identity, seeds reference data and warms the search model before the server starts listening.</summary>
public sealed class StartupService(MigrationRunner migrations, InstanceBootstrap bootstrap, SeedService seed, CatalogModel catalog, IStore store,
    SharedPasswordAuthenticator auth, ITokenStore tokens, OutboxDispatcher dispatcher, InstanceInfo info, WsiOptions options, ILogger<StartupService> log) : IHostedService
{
    public async Task StartAsync(CancellationToken ct)
    {
        IReadOnlyList<string> applied = await migrations.RunAsync(ct);
        await bootstrap.RunAsync(ct);
        await seed.RunAsync(ct);
        await tokens.DeleteOutdatedAsync(auth.Fingerprint, ct);
        await catalog.LoadAllAsync(store, ct);
        await dispatcher.DispatchPendingAsync(ct);
        long free = 0;
        try { free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(options.FilesDir))!).AvailableFreeSpace; }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException) { }
        log.LogInformation(
            "Workshop Inventory Server {Version} started; Server API {ServerApiVersion}; instanceId {InstanceId}; epoch {Epoch}; schema migrations {Migrations} (applied now: {AppliedNow}); files {Files}; backups {Backups}; free space {FreeBytes} bytes",
            options.ServerVersion, options.ServerApiVersion, info.InstanceId, info.Epoch, string.Join(",", await migrations.AppliedAsync(ct)),
            applied.Count, options.FilesDir, options.BackupsDir, free);
    }

    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;
}
