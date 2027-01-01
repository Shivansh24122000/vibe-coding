using HireFlow.Application.Common.Interfaces;

namespace HireFlow.Infrastructure.Storage;

/// <summary>
/// Production default scanner. No external anti-malware provider is configured for the MVP yet, so
/// every scan reports <see cref="FileScanVerdict.Unavailable"/> and uploads stay quarantined rather
/// than becoming downloadable. This intentionally fails closed.
/// </summary>
public sealed class FailClosedFileScanner : IFileScanner
{
    public Task<FileScanVerdict> ScanAsync(Stream content, CancellationToken cancellationToken = default) =>
        Task.FromResult(FileScanVerdict.Unavailable);
}

/// <summary>
/// Deterministic local development/testing scanner double. It is only registered outside the
/// Production environment (see Program.cs); it treats a readable PDF as clean so the versioned
/// resume workflow can be exercised locally without an external scanner service.
/// </summary>
public sealed class DevelopmentFileScanner : IFileScanner
{
    public async Task<FileScanVerdict> ScanAsync(Stream content, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (!content.CanSeek)
        {
            throw new InvalidOperationException("The scanner double requires a seekable stream.");
        }

        content.Position = 0;
        var header = new byte[5];
        var read = await content.ReadAsync(header, cancellationToken);
        content.Position = 0;
        return read == header.Length && header.AsSpan().SequenceEqual("%PDF-"u8)
            ? FileScanVerdict.Clean
            : FileScanVerdict.Infected;
    }
}
