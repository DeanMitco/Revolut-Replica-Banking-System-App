using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using RevolutReplica.Identity.Api.Domain;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace RevolutReplica.Identity.Api.Endpoints.Authentication;

public class AuthorizationController : Controller
{
    private readonly UserManager<ApplicationUser> _userManager;

    public AuthorizationController(UserManager<ApplicationUser> userManager)
    {
        _userManager = userManager;
    }

    [HttpGet("~/connect/authorize")]
    public async Task<IActionResult> Authorize()
    {
        var request = HttpContext.GetOpenIddictServerRequest()
            ?? throw new InvalidOperationException("The OpenID Connect request is unavailable.");

        var authentication = await HttpContext.AuthenticateAsync(IdentityConstants.ApplicationScheme);
        if (!authentication.Succeeded || authentication.Principal is null)
        {
            if (request.HasPromptValue(PromptValues.None))
            {
                return Forbid(new AuthenticationProperties(new Dictionary<string, string?>
                {
                    [OpenIddictServerAspNetCoreConstants.Properties.Error] = Errors.LoginRequired
                }), OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
            }

            var returnUrl = Request.PathBase.ToUriComponent() + Request.Path.ToUriComponent() + Request.QueryString.ToUriComponent();
            return Challenge(new AuthenticationProperties
            {
                RedirectUri = returnUrl
            }, IdentityConstants.ApplicationScheme);
        }

        ApplicationUser? user = await _userManager.GetUserAsync(authentication.Principal);
        if (user is null)
        {
            return Unauthorized();
        }

        // Consent and authorization code issuance have not been implemented yet.
        return StatusCode(StatusCodes.Status501NotImplemented);
    }
}
