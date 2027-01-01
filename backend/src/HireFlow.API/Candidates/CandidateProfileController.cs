using HireFlow.API.Auth;
using HireFlow.API.Middleware;
using HireFlow.Application.Authorization;
using HireFlow.Application.Candidates;
using HireFlow.Application.Common.Exceptions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;

namespace HireFlow.API.Candidates;

[ApiController]
[Authorize(Roles = AppRoles.Candidate)]
[Route("api/v1/candidates/me")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class CandidateProfileController(ICandidateService candidates) : ControllerBase
{
    private const long UploadRequestLimit = 6 * 1024 * 1024;

    [HttpGet]
    public async Task<CandidateProfileView> Get(CancellationToken cancellationToken) =>
        Present(await candidates.GetProfileAsync(Actor(), cancellationToken));

    [HttpPut]
    [RequestSizeLimit(65536)]
    public async Task<CandidateProfileView> Update(CandidateProfileContent content, CancellationToken cancellationToken) =>
        Present(await candidates.UpdateProfileAsync(content, ExpectedVersion(), Actor(),
            RequestTraceMiddleware.ResolveTraceId(HttpContext), cancellationToken));

    [HttpGet("documents")]
    public Task<IReadOnlyList<CandidateDocumentView>> ListDocuments(CancellationToken cancellationToken) =>
        candidates.ListDocumentsAsync(Actor(), cancellationToken);

    [HttpPost("documents")]
    [RequestSizeLimit(UploadRequestLimit)]
    public async Task<IActionResult> UploadDocument()
    {
        var cancellationToken = HttpContext.RequestAborted;
        var upload = await ReadUploadAsync(cancellationToken);
        var document = await candidates.UploadDocumentAsync(upload, Actor(),
            RequestTraceMiddleware.ResolveTraceId(HttpContext), cancellationToken);
        return Created($"/api/v1/documents/{document.DocumentId}/download", document);
    }

    private async Task<CandidateDocumentUpload> ReadUploadAsync(CancellationToken cancellationToken)
    {
        // Buffer the bounded request body once so multipart section parsing never depends on the
        // server's request stream behaviour; the 6 MB envelope cap and 5 MB file cap keep memory
        // use small and deterministic.
        if (Request.ContentLength is { } length && length > UploadRequestLimit)
        {
            throw new PayloadTooLargeAppException(
                "The resume must be 5 MB or smaller.", "CANDIDATE_DOCUMENT_TOO_LARGE");
        }

        await using var envelope = new MemoryStream();
        var chunk = new byte[81920];
        while (true)
        {
            int read;
            try
            {
                read = await Request.Body.ReadAsync(chunk, cancellationToken);
            }
            catch (BadHttpRequestException exception) when (exception.StatusCode == StatusCodes.Status413PayloadTooLarge)
            {
                throw new PayloadTooLargeAppException(
                    "The resume must be 5 MB or smaller.", "CANDIDATE_DOCUMENT_TOO_LARGE");
            }
            catch (IOException)
            {
                throw new ValidationAppException("The multipart upload could not be read.",
                    new Dictionary<string, string[]> { ["file"] = ["Attach a PDF resume file."] },
                    "CANDIDATE_DOCUMENT_INVALID");
            }

            if (read == 0)
            {
                break;
            }

            if (envelope.Length + read > UploadRequestLimit)
            {
                throw new PayloadTooLargeAppException(
                    "The resume must be 5 MB or smaller.", "CANDIDATE_DOCUMENT_TOO_LARGE");
            }

            envelope.Write(chunk, 0, read);
        }

        if (!MediaTypeHeaderValue.TryParse(Request.ContentType, out var mediaType)
            || !mediaType.MediaType.Equals("multipart/form-data", StringComparison.OrdinalIgnoreCase))
        {
            throw new UnsupportedMediaTypeAppException(
                "Upload a PDF resume using multipart/form-data.", "CANDIDATE_DOCUMENT_UNSUPPORTED");
        }

        var boundary = HeaderUtilities.RemoveQuotes(mediaType.Boundary).Value;
        if (string.IsNullOrWhiteSpace(boundary))
        {
            throw new ValidationAppException("The multipart request boundary is missing.",
                new Dictionary<string, string[]> { ["file"] = ["Attach a PDF resume file."] },
                "CANDIDATE_DOCUMENT_INVALID");
        }

        envelope.Position = 0;
        try
        {
            var reader = new MultipartReader(boundary, envelope);
            MultipartSection? section;
            while ((section = await reader.ReadNextSectionAsync(cancellationToken)) is not null)
            {
                if (!ContentDispositionHeaderValue.TryParse(section.ContentDisposition, out var disposition)
                    || !disposition.DispositionType.Equals("form-data", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var name = HeaderUtilities.RemoveQuotes(disposition.Name).Value;
                var fileName = disposition.FileNameStar.HasValue
                    ? HeaderUtilities.RemoveQuotes(disposition.FileNameStar).Value
                    : HeaderUtilities.RemoveQuotes(disposition.FileName).Value;
                if (!string.Equals(name, "file", StringComparison.OrdinalIgnoreCase)
                    && string.IsNullOrWhiteSpace(fileName))
                {
                    continue;
                }

                if (string.IsNullOrWhiteSpace(fileName))
                {
                    throw new ValidationAppException("Attach a PDF resume file.",
                        new Dictionary<string, string[]> { ["file"] = ["A resume file is required."] },
                        "CANDIDATE_DOCUMENT_REQUIRED");
                }

                var content = await ReadBoundedAsync(section.Body, CandidateProfileRules.MaxDocumentBytes, cancellationToken);
                return new CandidateDocumentUpload(content, fileName, section.ContentType);
            }
        }
        catch (InvalidDataException)
        {
            throw new ValidationAppException("The multipart upload could not be read.",
                new Dictionary<string, string[]> { ["file"] = ["Attach a PDF resume file."] },
                "CANDIDATE_DOCUMENT_INVALID");
        }

        throw new ValidationAppException("Attach a PDF resume file.",
            new Dictionary<string, string[]> { ["file"] = ["A resume file is required."] },
            "CANDIDATE_DOCUMENT_REQUIRED");
    }

    private static async Task<MemoryStream> ReadBoundedAsync(Stream source, int maxBytes, CancellationToken cancellationToken)
    {
        var buffer = new MemoryStream();
        var chunk = new byte[81920];
        while (true)
        {
            var read = await source.ReadAsync(chunk, cancellationToken);
            if (read == 0)
            {
                break;
            }

            if (buffer.Length + read > maxBytes)
            {
                await buffer.DisposeAsync();
                throw new PayloadTooLargeAppException(
                    "The resume must be 5 MB or smaller.", "CANDIDATE_DOCUMENT_TOO_LARGE");
            }

            buffer.Write(chunk, 0, read);
        }

        buffer.Position = 0;
        return buffer;
    }

    private CandidateProfileView Present(CandidateProfileResult result)
    {
        Response.Headers.ETag = $"\"{Convert.ToBase64String(result.RowVersion)}\"";
        return result.Profile;
    }

    private Guid Actor() => Guid.TryParse(User.FindFirst(AuthClaims.UserId)?.Value, out var actor)
        ? actor : throw new UnauthorizedAppException();

    private byte[] ExpectedVersion()
    {
        var value = Request.Headers.IfMatch.ToString();
        if (string.IsNullOrWhiteSpace(value)) throw new PreconditionRequiredAppException();

        var bytes = new byte[8];
        if (value.Length == 14 && value[0] == '"' && value[^1] == '"'
            && Convert.TryFromBase64Chars(value.AsSpan(1, 12), bytes, out var length) && length == bytes.Length)
        {
            return bytes;
        }

        throw new PreconditionFailedAppException("Use the current candidate profile ETag.");
    }
}
