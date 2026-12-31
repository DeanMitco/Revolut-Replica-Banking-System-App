using System.Security.Claims;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using RevolutReplica.Identity.Api.Domain;
using RevolutReplica.Identity.Api.Endpoints.Kyc;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace RevolutReplica.Identity.Api.Endpoints.Authentication;

public class AuthorizationController : Controller
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IOpenIddictApplicationManager _applicationManager;
    private readonly SignInManager<ApplicationUser> _signInManager;

    public AuthorizationController(UserManager<ApplicationUser> userManager, IOpenIddictApplicationManager applicationManager,
        SignInManager<ApplicationUser> signInManager)
    {
        _userManager = userManager;
        _applicationManager = applicationManager;
        _signInManager = signInManager;
    }

    [HttpGet("~/connect/authorize")]
    public async Task<IActionResult> Authorize()
    {
        var request = HttpContext.GetOpenIddictServerRequest()
            ?? throw new InvalidOperationException("The OpenID Connect request is unavailable.");

        var authentication = await HttpContext.AuthenticateAsync(IdentityConstants.ApplicationScheme);
        if (!authentication.Succeeded || authentication.Principal is null || RequiresFreshLogin(request, authentication))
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
        if (await _signInManager.ValidateSecurityStampAsync(authentication.Principal) is null ||
            !await _signInManager.CanSignInAsync(user) || await _userManager.IsLockedOutAsync(user))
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

        if (!authentication.Succeeded || authentication.Principal is null || RequiresFreshLogin(request, authentication))
        {
            return Unauthorized();
        }

        ApplicationUser? user = await _userManager.GetUserAsync(authentication.Principal);
        if (user is null)
        {
            return Unauthorized();
        }
        if (await _signInManager.ValidateSecurityStampAsync(authentication.Principal) is null ||
            !await _signInManager.CanSignInAsync(user) || await _userManager.IsLockedOutAsync(user))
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
        if (decision != "deny" && decision != "allow")
        {
            return BadRequest();
        }

        if (decision == "allow")
        {
            ClaimsIdentity identity = new(TokenValidationParameters.DefaultAuthenticationType, Claims.Name, Claims.Role);
            identity.SetClaim(Claims.Subject, await _userManager.GetUserIdAsync(user));
            identity.SetScopes(request.GetScopes());
            identity.SetResources(KycController.Audience);
            // This claim stays inside the encrypted code and has no token destination.
            identity.SetClaim(TokenController.SecurityStampClaim, await _userManager.GetSecurityStampAsync(user));
            if (authentication.Properties?.IssuedUtc is { } signedInAt)
            {
                identity.SetClaim(Claims.AuthenticationTime, signedInAt.ToUnixTimeSeconds());
                identity.FindFirst(Claims.AuthenticationTime)!.SetDestinations(Destinations.IdentityToken);
            }
            return SignIn(new ClaimsPrincipal(identity), OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        }

        return Forbid(new AuthenticationProperties(new Dictionary<string, string?>
        {
            [OpenIddictServerAspNetCoreConstants.Properties.Error] = Errors.AccessDenied
        }), OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    private bool RequiresFreshLogin(OpenIddictRequest request, AuthenticateResult authentication)
    {
        var freshLogin = TempData.Peek("FreshLoginReturnUrl") as string;
        var loginQuery = QueryHelpers.ParseQuery(
            Uri.TryCreate(new Uri("https://localhost"), freshLogin, out var loginUri) ? loginUri.Query : null);
        var loggedInForRequest = !string.IsNullOrEmpty(request.RequestUri)
            && loginQuery.TryGetValue("client_id", out var clientId) && clientId == request.ClientId
            && loginQuery.TryGetValue("request_uri", out var requestUri) && requestUri == request.RequestUri;
        if ((request.HasPromptValue(PromptValues.Login) || request.MaxAge is 0) && !loggedInForRequest)
        {
            return true;
        }

        return request.MaxAge is > 0 &&
            (authentication.Properties?.IssuedUtc is not { } signedInAt ||
             (DateTimeOffset.UtcNow - signedInAt).TotalSeconds > request.MaxAge.Value);
    }
}
