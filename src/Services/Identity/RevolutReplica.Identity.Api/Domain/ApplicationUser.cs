using Microsoft.AspNetCore.Identity;

namespace RevolutReplica.Identity.Api.Domain
{
    public class ApplicationUser : IdentityUser
    {
        public KycStatus KycStatus { get; set; } = KycStatus.Pending;



    }
}
