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
/// for the owning candidate or assigned-application staff resolved from the access token.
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
        var download = await candidates.DownloadDocumentAsync(id, Actor(), Permissions(),
            RequestTraceMiddleware.ResolveTraceId(HttpContext), cancellationToken);
        return File(download.Content, download.ContentType, download.OriginalName);
    }

    private Guid Actor() => Guid.TryParse(User.FindFirst(AuthClaims.UserId)?.Value, out var actor)
        ? actor : throw new UnauthorizedAppException();

    private IReadOnlySet<string> Permissions() => User.FindAll(AuthClaims.Permission)
        .Select(claim => claim.Value)
        .ToHashSet(StringComparer.Ordinal);
}
