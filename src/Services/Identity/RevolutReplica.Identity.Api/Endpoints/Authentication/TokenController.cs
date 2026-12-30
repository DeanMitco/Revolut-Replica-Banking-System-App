using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using RevolutReplica.Identity.Api.Domain;

namespace RevolutReplica.Identity.Api.Endpoints.Authentication
{
    public class TokenController : Controller
    {
        internal const string SecurityStampClaim = "identity_security_stamp";
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly SignInManager<ApplicationUser> _signInManager;
        public TokenController(UserManager<ApplicationUser> userManager, SignInManager<ApplicationUser> signInManager)
        {
            _userManager = userManager;
            _signInManager = signInManager;
        }


        [HttpPost("~/connect/token")]
        public async Task<IActionResult> Exchange()
        {
            var request = HttpContext.GetOpenIddictServerRequest() ?? throw new InvalidOperationException("The OpenID Connect request is unavailable.");

            if (request.IsAuthorizationCodeGrantType())
            {
                var authentication = await HttpContext.AuthenticateAsync(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
                var subject = authentication.Principal?.GetClaim(OpenIddictConstants.Claims.Subject);
                ApplicationUser? user = string.IsNullOrEmpty(subject) ? null : await _userManager.FindByIdAsync(subject);
                if (!authentication.Succeeded || user is null ||
                    !await _signInManager.CanSignInAsync(user) || await _userManager.IsLockedOutAsync(user) ||
                    authentication.Principal!.GetClaim(SecurityStampClaim) != await _userManager.GetSecurityStampAsync(user))
                {
                    return Forbid(new AuthenticationProperties(new Dictionary<string, string?>
                    {
                        [OpenIddictServerAspNetCoreConstants.Properties.Error] = OpenIddictConstants.Errors.InvalidGrant,
                        [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = "The authorization is no longer valid."
                    }), OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
                }
                return SignIn(authentication.Principal!, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
            }
            return Forbid(new AuthenticationProperties(new Dictionary<string, string?>
            {
                [OpenIddictServerAspNetCoreConstants.Properties.Error] = OpenIddictConstants.Errors.UnsupportedGrantType
            }), OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        }

    }
}
