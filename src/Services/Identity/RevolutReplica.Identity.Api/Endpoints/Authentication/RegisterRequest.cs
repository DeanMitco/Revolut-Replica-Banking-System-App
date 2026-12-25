using System.ComponentModel.DataAnnotations;

namespace RevolutReplica.Identity.Api.Endpoints.Authentication
{
    public class RegisterRequest
    {
        [EmailAddress]
        public string Email { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;
    }
}
