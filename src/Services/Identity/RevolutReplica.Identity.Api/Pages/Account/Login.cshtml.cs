using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using RevolutReplica.Identity.Api.Domain;

namespace RevolutReplica.Identity.Api.Pages.Account
{
    public class LoginModel : PageModel
    {
        private readonly SignInManager<ApplicationUser> _signInManager;

        public LoginModel(SignInManager<ApplicationUser> signInManager)
        {
            _signInManager = signInManager;
        }

        [BindProperty]
        [Required, EmailAddress]
        public string Email { get; set; } = string.Empty;

        [BindProperty]
        [Required, DataType(DataType.Password)]
        public string Password { get; set; } = string.Empty;

        [BindProperty(SupportsGet = true)]
        public string? ReturnUrl { get; set; }

        public IActionResult OnGet()
        {
            if (!Request.IsHttps)
            {
                return BadRequest("HTTPS is required.");
            }

            if (!string.IsNullOrEmpty(ReturnUrl) && !Url.IsLocalUrl(ReturnUrl))
            {
                return BadRequest("Invalid return URL.");
            }

            return Page();
        }

        public async Task<IActionResult> OnPostAsync()
        {
            if (!Request.IsHttps)
            {
                return BadRequest("HTTPS is required.");
            }

            if (!string.IsNullOrEmpty(ReturnUrl) && !Url.IsLocalUrl(ReturnUrl))
            {
                return BadRequest("Invalid return URL.");
            }

            if (!ModelState.IsValid)
            {
                Password = string.Empty;
                return Page();
            }

            var result = await _signInManager.PasswordSignInAsync(Email, Password, isPersistent: false, lockoutOnFailure: true);

            if (!result.Succeeded)
            {
                ModelState.AddModelError(string.Empty, "Invalid login attempt.");
                Password = string.Empty;
                ModelState.Remove(nameof(Password));
                return Page();
            }

            if (!string.IsNullOrEmpty(ReturnUrl))
            {
                TempData["FreshLoginReturnUrl"] = ReturnUrl;
                return LocalRedirect(ReturnUrl);
            }

            return RedirectToPage("/Index");
        }
    }
}
