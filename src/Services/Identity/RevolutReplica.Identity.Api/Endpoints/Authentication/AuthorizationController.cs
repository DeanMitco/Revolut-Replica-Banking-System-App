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
    private readonly IOpenIddictApplicationManager _applicationManager;

    public AuthorizationController(UserManager<ApplicationUser> userManager, IOpenIddictApplicationManager applicationManager)
    {
        _userManager = userManager;
        _applicationManager = applicationManager;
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

        var clientId = request.ClientId!;
        var application = await _applicationManager.FindByClientIdAsync(clientId);
        if (application is null)
        {
            return BadRequest();
        }

        if (await _applicationManager.GetConsentTypeAsync(application) != ConsentTypes.Explicit)
        {
            return StatusCode(StatusCodes.Status501NotImplemented);
        }

        if (request.HasPromptValue(PromptValues.None))
        {
            return Forbid(new AuthenticationProperties(new Dictionary<string, string?>
            {
                [OpenIddictServerAspNetCoreConstants.Properties.Error] = Errors.ConsentRequired
            }), OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        }

        var displayName = await _applicationManager.GetDisplayNameAsync(application);
        var model = new ConsentViewModel(string.IsNullOrWhiteSpace(displayName) ? clientId : displayName, request.GetScopes().ToArray());
        return View("Consent", model);
    }

    [HttpPost("~/connect/authorize")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Decide([FromForm] string? decision)
    {
        var authentication = await HttpContext.AuthenticateAsync(IdentityConstants.ApplicationScheme);

        var request = HttpContext.GetOpenIddictServerRequest()
            ?? throw new InvalidOperationException("The OpenID Connect request is unavailable.");

        if (!authentication.Succeeded || authentication.Principal is null)
        {
            return Unauthorized();
        }

        ApplicationUser? user = await _userManager.GetUserAsync(authentication.Principal);
        if (user is null)
        {
            return Unauthorized();
        }

        var clientId = request.ClientId!;
        var application = await _applicationManager.FindByClientIdAsync(clientId);
        if (application is null)
        {
            return BadRequest();
        }

        if (await _applicationManager.GetConsentTypeAsync(application) != ConsentTypes.Explicit)
        {
            return StatusCode(StatusCodes.Status501NotImplemented);
        }

        if (decision != "deny")
        {
            return BadRequest();
        }
        return Forbid(new AuthenticationProperties(new Dictionary<string, string?>
        {
            [OpenIddictServerAspNetCoreConstants.Properties.Error] = Errors.AccessDenied
        }), OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }
}
