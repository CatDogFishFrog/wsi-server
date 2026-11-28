using System.Text.Json.Nodes;

namespace Wsi.Application;

public sealed record JobInfo(Guid Id, string Kind, string Status, long Done, long Total, JsonObject? Result, string? Error);

public interface IJobQueue
{
    Task<Guid> EnqueueAsync(string kind, JsonObject payload, CancellationToken ct);
    Task<JobInfo?> GetAsync(Guid id, CancellationToken ct);
}

public sealed record JobContext(Guid Id, JsonObject Payload, Func<long, long, Task> ReportProgress);

public interface IJobHandler
{
    string Kind { get; }
    Task<JsonObject?> RunAsync(JobContext ctx, CancellationToken ct);
}

public interface IImportStore
{
    Task<Guid> SaveAsync(byte[] content, string fileName, CancellationToken ct);
    Task<byte[]?> LoadAsync(Guid importId, CancellationToken ct);
}
