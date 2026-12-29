namespace HireFlow.Application.Admin;

public interface IMasterDataService
{
    Task<PagedResult<MasterValue>> ListAsync(string type, MasterQuery query, CancellationToken cancellationToken);
    Task<MasterValue> GetAsync(string type, long id, bool includeInactive, CancellationToken cancellationToken);
    Task<MasterValue> SaveAsync(string type, long? id, MasterChange change, byte[]? version, Guid actor,
        string traceId, CancellationToken cancellationToken);
}

public sealed record MasterValue(long Id, string Name, string? Code, bool IsActive, byte[] Version);
public sealed record MasterQuery(int Page, int PageSize, string? Search, bool IncludeInactive);
public sealed record MasterChange(string Name, string? Code, bool IsActive);
