using Microsoft.AspNetCore.Identity;

public class User : IdentityUser
{
    public string Role { get; set; }
    public DateTime CreatedAt { get; set; }

    // Optional: stored file name of the profile photo, null when the user hasn't uploaded one.
    public string? ProfilePhoto { get; set; }
}

// With nullable reference types on, [ApiController] treats every non-nullable property as required,
// so optional inputs MUST be declared nullable (string?, IFormFile?) or requests without them get a 400.
public class RegisterModel
{
    public string Email { get; set; }
    public string Password { get; set; }
    public string? UserName { get; set; }          // optional: defaults to the email
    // NOTE: no Role here on purpose - the role is always assigned server-side,
    // never accepted from the client (prevents self-registering as Admin).
    public IFormFile? ProfilePhoto { get; set; }   // optional
}


public class LoginModel
{
    public string Email { get; set; }
    public string Password { get; set; }
}

public class ChangePasswordModel
{
    public string CurrentPassword { get; set; }
    public string NewPassword { get; set; }
}

// Partial update: send only the fields you want to change.
public class UpdateProfileModel
{
    public string? Email { get; set; }
    public string? UserName { get; set; }
    public string? ProfilePhoto { get; set; } // Base64 encoded string
    // Required only when changing Email - re-authenticates the user before a sensitive change.
    public string? CurrentPassword { get; set; }
}

public class TokenRefreshModel
{
    // The opaque refresh token returned by login/register/refresh (NOT the JWT access token).
    public string RefreshToken { get; set; }
}

