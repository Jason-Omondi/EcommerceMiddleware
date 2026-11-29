using Microsoft.AspNetCore.Identity;

public class User : IdentityUser
{
    public string Role { get; set; }
    public DateTime CreatedAt { get; set; }

    public string ProfilePhoto { get; set; }
}

public class RegisterModel
{
    public string Email { get; set; }
    public string Password { get; set; }
    public string UserName { get; set; }
    // NOTE: no Role here on purpose - the role is always assigned server-side,
    // never accepted from the client (prevents self-registering as Admin).
    public IFormFile ProfilePhoto { get; set; } // New field for profile photo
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

public class UpdateProfileModel
{
    public string Email { get; set; }
    public string UserName { get; set; }
    public string ProfilePhoto { get; set; } // Base64 encoded string
    // Required only when changing Email - re-authenticates the user before a sensitive change.
    public string CurrentPassword { get; set; }
}

public class TokenRefreshModel
{
    // The opaque refresh token returned by login/register/refresh (NOT the JWT access token).
    public string RefreshToken { get; set; }
}

