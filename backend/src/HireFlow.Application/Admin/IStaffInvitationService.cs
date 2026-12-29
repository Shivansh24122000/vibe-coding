namespace HireFlow.Application.Admin;

public interface IStaffInvitationService
{
    Task AcceptInvitationAsync(Guid userId, string token, string password, string traceId, CancellationToken cancellationToken);
}
