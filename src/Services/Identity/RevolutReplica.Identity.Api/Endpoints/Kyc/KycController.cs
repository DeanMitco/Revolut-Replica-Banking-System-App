using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using OpenIddict.Abstractions;
using OpenIddict.Validation.AspNetCore;
using RevolutReplica.Identity.Api.Domain;

namespace RevolutReplica.Identity.Api.Endpoints.Kyc;

[ApiController]
[Route("api/v1/kyc")]
[Authorize(AuthenticationSchemes = OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme)]
public class KycController(UserManager<ApplicationUser> users, SignInManager<ApplicationUser> signInManager) : ControllerBase
{
    public const string ReadScope = "kyc.read";
    public const string Audience = "identity-api";

    [HttpGet("me")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> GetMine()
    {
        if (!User.HasScope(ReadScope))
        {
            return Forbid(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme);
        }

        var subject = User.GetClaim(OpenIddictConstants.Claims.Subject);
        var user = string.IsNullOrEmpty(subject) ? null : await users.FindByIdAsync(subject);
        if (user is null)
        {
            return Challenge(new AuthenticationProperties(new Dictionary<string, string?>
            {
                [OpenIddictValidationAspNetCoreConstants.Properties.Error] = OpenIddictConstants.Errors.InvalidToken
            }), OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme);
        }
        if (!await signInManager.CanSignInAsync(user) || await users.IsLockedOutAsync(user))
        {
            return Forbid(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme);
        }

        return Ok(new KycStatusResponse(user.KycStatus.ToString()));
    }
}

public sealed record KycStatusResponse(string Status);
