using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using RevolutReplica.Identity.Api.Domain;

namespace RevolutReplica.Identity.Api.Infrastructure
{
    public class IdentityAppDbContext : IdentityDbContext<ApplicationUser>
    {

        public IdentityAppDbContext(DbContextOptions<IdentityAppDbContext> options) : base(options)
        {
            
        }

    }
}
