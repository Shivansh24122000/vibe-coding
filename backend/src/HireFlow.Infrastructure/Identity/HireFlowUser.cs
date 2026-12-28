using Microsoft.AspNetCore.Identity;

namespace HireFlow.Infrastructure.Identity;

public sealed class HireFlowUser : IdentityUser<Guid>
{
    public bool IsActive { get; set; } = true;
}
