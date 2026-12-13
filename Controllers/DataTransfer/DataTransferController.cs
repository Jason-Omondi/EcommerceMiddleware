using EcommerceMiddleware.Config;
using EcommerceMiddleware.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;

namespace EcommerceMiddleware.Controllers.DataTransfer
{
    [ApiController]
    [Route("api/[controller]")]
    [EnableRateLimiting(DefaultConfigs.AUTH_RATE_LIMIT_POLICY)]
    public class DataTransferController : ControllerBase
    {
        private readonly UserManager<User> _userManager;
        private readonly SignInManager<User> _signInManager;
        private readonly IConfiguration _configuration;
        private readonly EcommerceDbContext _context;
        private readonly ILogger<DataTransferController> _logger;

        public DataTransferController(
            UserManager<User> userManager,
            SignInManager<User> signInManager,
            IConfiguration configuration,
            EcommerceDbContext context,
            ILogger<DataTransferController> logger)
        {
            _userManager = userManager;
            _signInManager = signInManager;
            _configuration = configuration;
            _context = context;
            _logger = logger;
        }

        //[HttpPost("register")]
        //[AllowAnonymous]
        //public async Task<IActionResult> Register([FromBody] RegisterModel model)
        //{
        //    var user = new User
        //    {
        //        UserName = model.Email,
        //        Email = model.Email,
        //        Role = "User",
        //        CreatedAt = DateTime.UtcNow
        //    };

        //    var result = await _userManager.CreateAsync(user, model.Password);

        //    if (result.Succeeded)
        //    {
        //        return Ok(new DefaultConfigs.DefaultResponse(
        //            DefaultConfigs.STATUS_SUCCESS,
        //            "User registered successfully!",
        //            null,
        //            true
        //        ));
        //    }

        //    return BadRequest(new DefaultConfigs.DefaultResponse(
        //        DefaultConfigs.STATUS_ERROR,
        //        DefaultConfigs.ERROR_MSG,
        //        null,
        //        result.Errors,
        //        false
        //    ));
        //}



        // multipart/form-data: an IFormFile cannot be bound from a JSON body.
        [HttpPost("register")]
        [AllowAnonymous]
        [RequestSizeLimit(DefaultConfigs.MAX_UPLOAD_BYTES + 64 * 1024)]
        public async Task<IActionResult> Register([FromForm] RegisterModel model)
        {
            if (model == null || string.IsNullOrWhiteSpace(model.Email) || string.IsNullOrEmpty(model.Password))
                return BadRequest(new DefaultConfigs.DefaultResponse(DefaultConfigs.STATUS_ERROR, "Email and Password are required.", null, null, false));

            //handle file
            string aviPhoto = null;
            if (model.ProfilePhoto != null)
            {
                try
                {
                    aviPhoto = await DefaultConfigs.SaveFileAsync(model.ProfilePhoto, UploadsPath);
                }
                catch (InvalidDataException ex)
                {
                    // Our own validation messages - safe to show to the client.
                    return BadRequest(new DefaultConfigs.DefaultResponse(DefaultConfigs.STATUS_ERROR, ex.Message, null, null, false));
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Profile photo upload failed during registration");
                    return StatusCode(500, new DefaultConfigs.DefaultResponse(DefaultConfigs.STATUS_ERROR, DefaultConfigs.ERROR_MSG, null, null, false));
                }
            }

            var user = new User
            {
                Email = model.Email,
                UserName = string.IsNullOrWhiteSpace(model.UserName) ? model.Email : model.UserName,
                Role = "User", // always server-assigned
                CreatedAt = DateTime.UtcNow,
                ProfilePhoto = aviPhoto,
            };

            var result = await _userManager.CreateAsync(user, model.Password);
            if (!result.Succeeded)
            {
                DeleteUpload(aviPhoto); // don't leave orphaned files from failed sign-ups
                var errors = string.Join(", ", result.Errors.Select(e => e.Description));
                return BadRequest(new DefaultConfigs.DefaultResponse(DefaultConfigs.STATUS_FAIL, errors, null, null, false));
            }

            var accessToken = GenerateAccessToken(user);
            var refreshToken = await IssueRefreshTokenAsync(user);

            string profilePhotoUrl = null;
            if (!string.IsNullOrEmpty(user.ProfilePhoto))
            {
                profilePhotoUrl = $"{Request.Scheme}://{Request.Host}/Uploads/{user.ProfilePhoto}";
            }
            return Ok(new DefaultConfigs.DefaultResponse(
                DefaultConfigs.STATUS_SUCCESS,
                "Request processed successfully!",
                accessToken,
                new { user.Email, user.UserName, ProfilePhotoUrl = profilePhotoUrl, RefreshToken = refreshToken },
                true));
        }



        [HttpPost("login")]
        [AllowAnonymous]
        public async Task<IActionResult> Login([FromBody] LoginModel model)
        {
            try
            {
                // Input validation
                if (model == null || string.IsNullOrWhiteSpace(model.Email) || string.IsNullOrWhiteSpace(model.Password))
                {
                    return BadRequest(new DefaultConfigs.DefaultResponse(
                        DefaultConfigs.STATUS_ERROR,
                        "Invalid input: Email and Password are required",
                        null
                    ));
                }

                // Look the user up by email (UserName can now differ from Email).
                var user = await _userManager.FindByEmailAsync(model.Email);
                if (user == null)
                {
                    return Unauthorized(new DefaultConfigs.DefaultResponse(DefaultConfigs.STATUS_ERROR, "Invalid login credentials", null));
                }

                var result = await _signInManager.CheckPasswordSignInAsync(user, model.Password, lockoutOnFailure: true);

                // Successful login
                if (result.Succeeded)
                {
                    var accessToken = GenerateAccessToken(user);
                    var refreshToken = await IssueRefreshTokenAsync(user);
                    return Ok(new DefaultConfigs.DefaultResponse(
                        DefaultConfigs.STATUS_SUCCESS,
                        "Login successful",
                        accessToken,
                        new { RefreshToken = refreshToken },
                        true
                    ));
                }

                // Specific failure scenarios
                if (result.IsLockedOut)
                {
                    return Unauthorized(new DefaultConfigs.DefaultResponse(
                        DefaultConfigs.STATUS_ERROR,
                        "Account is locked. Please try again later or reset your password.",
                        null
                    ));
                }

                if (result.IsNotAllowed)
                {
                    return Unauthorized(new DefaultConfigs.DefaultResponse(
                        DefaultConfigs.STATUS_ERROR,
                        "Login not allowed. Please confirm your email or contact support.",
                        null
                    ));
                }

                // Generic unauthorized response
                return Unauthorized(new DefaultConfigs.DefaultResponse(
                    DefaultConfigs.STATUS_ERROR,
                    "Invalid login credentials",
                    null
                ));
            }
            catch (Exception ex)
            {
                // Full details go to the server log only - never to the client.
                _logger.LogError(ex, "Login attempt failed");
                return StatusCode(500, new DefaultConfigs.DefaultResponse(DefaultConfigs.STATUS_ERROR, DefaultConfigs.ERROR_MSG, null, null, false));
            }
        }


        /// <summary>
        /// Exchanges a valid refresh token for a new access token + refresh token (rotation).
        /// Expired JWTs are no longer accepted here.
        /// </summary>
        [HttpPost("refresh")]
        [AllowAnonymous]
        public async Task<IActionResult> RefreshToken([FromBody] TokenRefreshModel model)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(model?.RefreshToken))
                {
                    return BadRequest(new DefaultConfigs.DefaultResponse(DefaultConfigs.STATUS_ERROR, "Refresh token is required.", null));
                }

                var hash = HashToken(model.RefreshToken);
                var stored = await _context.RefreshTokens.SingleOrDefaultAsync(t => t.TokenHash == hash);
                if (stored == null)
                {
                    return Unauthorized(new DefaultConfigs.DefaultResponse(DefaultConfigs.STATUS_ERROR, "Invalid refresh token.", null));
                }

                if (stored.RevokedAt != null)
                {
                    // A rotated-out token was replayed: assume it was stolen and kill every session for this user.
                    _logger.LogWarning("Revoked refresh token reused for user {UserId}; revoking all sessions", stored.UserId);
                    await RevokeAllRefreshTokensAsync(stored.UserId);
                    return Unauthorized(new DefaultConfigs.DefaultResponse(DefaultConfigs.STATUS_ERROR, "Invalid refresh token.", null));
                }

                if (stored.ExpiresAt <= DateTime.UtcNow)
                {
                    return Unauthorized(new DefaultConfigs.DefaultResponse(DefaultConfigs.STATUS_ERROR, "Refresh token expired. Please log in again.", null));
                }

                var user = await _userManager.FindByIdAsync(stored.UserId);
                if (user == null || await _userManager.IsLockedOutAsync(user))
                {
                    return Unauthorized(new DefaultConfigs.DefaultResponse(DefaultConfigs.STATUS_ERROR, "Invalid refresh token.", null));
                }

                var newRefreshToken = GenerateRefreshTokenValue();
                stored.RevokedAt = DateTime.UtcNow;
                stored.ReplacedByTokenHash = HashToken(newRefreshToken);
                AddRefreshToken(user, newRefreshToken);
                await _context.SaveChangesAsync();

                return Ok(new DefaultConfigs.DefaultResponse(
                    DefaultConfigs.STATUS_SUCCESS,
                    "Request Processed successfully!",
                    GenerateAccessToken(user),
                    new { RefreshToken = newRefreshToken },
                    true
                ));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Token refresh failed");
                return StatusCode(500, new DefaultConfigs.DefaultResponse(DefaultConfigs.STATUS_ERROR, DefaultConfigs.ERROR_MSG, null, null, false));
            }
        }


        /// <summary>Revokes a refresh token (logout). Always returns 200 so it can't be used to probe tokens.</summary>
        [HttpPost("logout")]
        [AllowAnonymous]
        public async Task<IActionResult> Logout([FromBody] TokenRefreshModel model)
        {
            if (!string.IsNullOrWhiteSpace(model?.RefreshToken))
            {
                var hash = HashToken(model.RefreshToken);
                var stored = await _context.RefreshTokens.SingleOrDefaultAsync(t => t.TokenHash == hash && t.RevokedAt == null);
                if (stored != null)
                {
                    stored.RevokedAt = DateTime.UtcNow;
                    await _context.SaveChangesAsync();
                }
            }
            return Ok(new DefaultConfigs.DefaultResponse(DefaultConfigs.STATUS_SUCCESS, "Logged out", null, null, true));
        }




        [HttpPut("update-profile")]
        [Authorize]
        public async Task<IActionResult> UpdateProfile([FromBody] UpdateProfileModel model)
        {
            var user = await GetCurrentUserAsync();
            if (user == null)
            {
                return NotFound(new DefaultConfigs.DefaultResponse(
                    DefaultConfigs.STATUS_FAIL,
                    "User not found",
                    null
                ));
            }

            if (!string.IsNullOrWhiteSpace(model.Email) && !string.Equals(model.Email, user.Email, StringComparison.OrdinalIgnoreCase))
            {
                // Changing the login email is sensitive: require the current password.
                if (string.IsNullOrEmpty(model.CurrentPassword) || !await _userManager.CheckPasswordAsync(user, model.CurrentPassword))
                {
                    return BadRequest(new DefaultConfigs.DefaultResponse(DefaultConfigs.STATUS_ERROR, "Current password is required to change email.", null));
                }

                // SetEmailAsync enforces RequireUniqueEmail, resets EmailConfirmed and rotates the security stamp.
                var emailResult = await _userManager.SetEmailAsync(user, model.Email);
                if (!emailResult.Succeeded)
                {
                    return BadRequest(new DefaultConfigs.DefaultResponse(DefaultConfigs.STATUS_ERROR, "Profile update failed", null, emailResult.Errors, false));
                }
                // TODO: send a confirmation link (GenerateEmailConfirmationTokenAsync) once an email sender exists.
            }

            if (!string.IsNullOrWhiteSpace(model.UserName) && model.UserName != user.UserName)
            {
                var nameResult = await _userManager.SetUserNameAsync(user, model.UserName);
                if (!nameResult.Succeeded)
                {
                    return BadRequest(new DefaultConfigs.DefaultResponse(DefaultConfigs.STATUS_ERROR, "Profile update failed", null, nameResult.Errors, false));
                }
            }

            return Ok(new DefaultConfigs.DefaultResponse(
                DefaultConfigs.STATUS_SUCCESS,
                "Profile updated successfully",
                null,
                null,
                true
            ));
        }


        [HttpPost("change-password")]
        [Authorize]
        public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordModel model)
        {
            var user = await GetCurrentUserAsync();
            if (user == null)
            {
                return NotFound(new DefaultConfigs.DefaultResponse(
                    DefaultConfigs.STATUS_FAIL,
                    "User not found",
                    null
                ));
            }

            var result = await _userManager.ChangePasswordAsync(user, model.CurrentPassword, model.NewPassword);

            if (result.Succeeded)
            {
                // Log out every other session after a password change.
                await RevokeAllRefreshTokensAsync(user.Id);
                return Ok(new DefaultConfigs.DefaultResponse(
                    DefaultConfigs.STATUS_SUCCESS,
                    "Password changed successfully",
                    null
                ));
            }

            return BadRequest(new DefaultConfigs.DefaultResponse(
                DefaultConfigs.STATUS_ERROR,
                "Password change failed",
                null,
                result.Errors
            ));
        }


        [HttpPost("forgot-password")]
        [AllowAnonymous]
        public async Task<IActionResult> ForgotPassword([FromBody] string email)
        {
            // Same response whether or not the account exists, so this can't be used to discover emails.
            var user = string.IsNullOrWhiteSpace(email) ? null : await _userManager.FindByEmailAsync(email);
            if (user != null)
            {
                var token = await _userManager.GeneratePasswordResetTokenAsync(user);
                // Send the token via email (not implemented here). Never return it in the response.
            }

            return Ok(new DefaultConfigs.DefaultResponse(
                DefaultConfigs.STATUS_SUCCESS,
                "If an account exists for that email, a password reset link has been sent.",
                null
            ));
        }

        //functions
        // A writable volume in production (the container's root filesystem is read-only).
        private string UploadsPath => _configuration["Storage:UploadsPath"] is { Length: > 0 } configured
            ? configured
            : Path.Combine(Directory.GetCurrentDirectory(), "Uploads");

        private void DeleteUpload(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return;
            var path = Path.Combine(UploadsPath, Path.GetFileName(fileName));
            if (System.IO.File.Exists(path)) System.IO.File.Delete(path);
        }

        // The JWT "sub" claim carries the user's Id (claim mapping is disabled in Program.cs).
        private Task<User> GetCurrentUserAsync()
        {
            var userId = User.FindFirstValue(JwtRegisteredClaimNames.Sub);
            return string.IsNullOrEmpty(userId) ? Task.FromResult<User>(null) : _userManager.FindByIdAsync(userId);
        }

        private string GenerateAccessToken(User user)
        {
            var claims = new List<Claim>
            {
                new Claim(JwtRegisteredClaimNames.Sub, user.Id),
                new Claim(JwtRegisteredClaimNames.Email, user.Email ?? string.Empty),
                new Claim(JwtRegisteredClaimNames.UniqueName, user.UserName ?? string.Empty),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
            };
            if (!string.IsNullOrEmpty(user.Role))
                claims.Add(new Claim("role", user.Role));

            var creds = new SigningCredentials(DefaultConfigs.GetJwtSigningKey(_configuration), SecurityAlgorithms.HmacSha256);
            var minutes = _configuration.GetValue("JwtSettings:TokenExpiryMinutes", 15);

            var token = new JwtSecurityToken(
                issuer: _configuration["JwtSettings:Issuer"],
                audience: _configuration["JwtSettings:Audience"],
                claims: claims,
                expires: DateTime.UtcNow.AddMinutes(minutes),
                signingCredentials: creds);

            return new JwtSecurityTokenHandler().WriteToken(token);
        }

        private async Task<string> IssueRefreshTokenAsync(User user)
        {
            var value = GenerateRefreshTokenValue();
            AddRefreshToken(user, value);
            await _context.SaveChangesAsync();
            return value;
        }

        private void AddRefreshToken(User user, string value)
        {
            var days = _configuration.GetValue("JwtSettings:RefreshTokenExpiryDays", 7);
            _context.RefreshTokens.Add(new RefreshToken
            {
                UserId = user.Id,
                TokenHash = HashToken(value),
                CreatedAt = DateTime.UtcNow,
                ExpiresAt = DateTime.UtcNow.AddDays(days),
            });
        }

        private async Task RevokeAllRefreshTokensAsync(string userId)
        {
            var now = DateTime.UtcNow;
            await _context.RefreshTokens
                .Where(t => t.UserId == userId && t.RevokedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now));
        }

        private static string GenerateRefreshTokenValue() =>
            WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(64));

        private static string HashToken(string value) =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));


        // Profile Management can be added here (GET/PUT)
    }
}
