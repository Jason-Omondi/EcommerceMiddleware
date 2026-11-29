namespace EcommerceMiddleware.Models
{
    /// <summary>
    /// Server-side record of an issued refresh token. Only a SHA-256 hash of the token is stored,
    /// so a database leak does not expose usable tokens. Tokens are single-use: each refresh
    /// revokes the presented token and issues a new one (rotation). Presenting an already-revoked
    /// token is treated as theft and revokes every active token for that user.
    /// </summary>
    public class RefreshToken
    {
        public int Id { get; set; }

        public string UserId { get; set; } = default!;
        public User User { get; set; } = default!;

        public string TokenHash { get; set; } = default!;

        public DateTime CreatedAt { get; set; }
        public DateTime ExpiresAt { get; set; }
        public DateTime? RevokedAt { get; set; }
        public string? ReplacedByTokenHash { get; set; }

        public bool IsActive => RevokedAt == null && DateTime.UtcNow < ExpiresAt;
    }
}
