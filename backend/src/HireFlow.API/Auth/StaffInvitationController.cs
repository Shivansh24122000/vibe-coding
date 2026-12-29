using System.ComponentModel.DataAnnotations;
using System.Text;
using HireFlow.API.Configuration;
using HireFlow.API.Middleware;
using HireFlow.Application.Admin;
using HireFlow.Application.Common.Exceptions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;

namespace HireFlow.API.Auth;

[ApiController]
[Route("api/v1/auth/accept-invitation")]
public sealed class StaffInvitationController(IStaffInvitationService invitations) : ControllerBase
{
    [HttpPost]
    [AllowAnonymous]
    [EnableRateLimiting(AuthRateLimitPolicies.PasswordReset)]
    [RequestSizeLimit(8192)]
    public async Task<IActionResult> Accept(StaffInvitationRequest request, CancellationToken cancellationToken)
    {
        string token;
        try
        {
            token = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(request.Token));
        }
        catch (FormatException)
        {
            throw new ValidationAppException("The staff invitation is invalid.", code: "INVALID_STAFF_INVITATION");
        }

        await invitations.AcceptInvitationAsync(request.UserId, token, request.Password,
            RequestTraceMiddleware.ResolveTraceId(HttpContext), cancellationToken);
        return NoContent();
    }
}

public sealed record StaffInvitationRequest(
    Guid UserId,
    [Required, StringLength(2048)] string Token,
    [Required, StringLength(128, MinimumLength = 15)] string Password);
