namespace HireFlow.Application.Common.Interfaces;

/// <summary>
/// Private object storage port. Object keys are server-generated opaque values; implementations
/// must never expose storage paths or public URLs to callers.
/// </summary>
public interface IFileStorage
{
    Task<string> SaveAsync(Stream content, CancellationToken cancellationToken = default);

    Task<Stream> OpenReadAsync(string objectKey, CancellationToken cancellationToken = default);

    Task DeleteIfExistsAsync(string objectKey, CancellationToken cancellationToken = default);
}

public enum FileScanVerdict
{
    Clean,
    Infected,
    Unavailable,
}

/// <summary>
/// Malware scanner port for quarantined uploads. Implementations fail closed: any transport,
/// timeout or parse failure must be reported as <see cref="FileScanVerdict.Unavailable"/>.
/// </summary>
public interface IFileScanner
{
    Task<FileScanVerdict> ScanAsync(Stream content, CancellationToken cancellationToken = default);
}
