using HireFlow.API.Auth;
using HireFlow.API.Middleware;
using HireFlow.Application.Authorization;
using HireFlow.Application.Candidates;
using HireFlow.Application.Common.Exceptions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HireFlow.API.Candidates;

/// <summary>
/// Authorized private document download. Only Ready versions are served, always as an attachment,
/// and authorization uses the owning candidate derived from the access token. Assigned-application
/// staff access will be added with JobApplications (HF-801/HF-803).
/// </summary>
[ApiController]
[Authorize]
[Route("api/v1/documents")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class DocumentsController(ICandidateService candidates) : ControllerBase
{
    private const string DocumentReadPolicy =
        AuthorizationPolicies.PermissionPrefix + PermissionCodes.CandidateDocumentRead;

    [HttpGet("{id:long}/download")]
    [Authorize(Policy = DocumentReadPolicy)]
    public async Task<IActionResult> Download(long id, CancellationToken cancellationToken)
    {
        var download = await candidates.DownloadDocumentAsync(id, Actor(),
            RequestTraceMiddleware.ResolveTraceId(HttpContext), cancellationToken);
        return File(download.Content, download.ContentType, download.OriginalName);
    }

    private Guid Actor() => Guid.TryParse(User.FindFirst(AuthClaims.UserId)?.Value, out var actor)
        ? actor : throw new UnauthorizedAppException();
}
