using Microsoft.IdentityModel.Tokens;
using System.Text;

namespace EcommerceMiddleware.Config
{

    public class DefaultConfigs
    {
        public static readonly int STATUS_SUCCESS = 1;
        public static readonly int STATUS_ERROR = 2;
        public static readonly int STATUS_FAIL = 0;
        public static readonly string DEFAULT_DATE_FORMAT = "yyyy-MM-dd";
        public static readonly string DEFAULT_DATE_TIME_FORMAT = "yyyy-MM-dd HH:mm:ss";
        public static readonly string ERROR_MSG = "An error occured while processing your request!";

        // Rate-limiter policy name applied to the auth endpoints (see Program.cs).
        public const string AUTH_RATE_LIMIT_POLICY = "auth";

        // Upload limits for profile photos.
        public const long MAX_UPLOAD_BYTES = 2 * 1024 * 1024; // 2 MB


        public struct DefaultResponse
        {
            public int status { get; set; }
            public string message { get; set; }
            public bool res { get; set; }
            public string? return_token { get; set; }
            public object? data { get; set; }

            public DefaultResponse(int status, string message, string? return_token, object? data = null, bool res = false)
            {
                this.status = status;
                this.message = message;
                this.return_token = return_token;
                this.data = data;
                this.res = res;
            }
        }

        /// <summary>
        /// Loads the JWT signing key from configuration (user-secrets / environment variable)
        /// and refuses weak or missing keys so the app can never run with a guessable key.
        /// </summary>
        public static SymmetricSecurityKey GetJwtSigningKey(IConfiguration configuration)
        {
            var secret = configuration["JwtSettings:SecretKey"];
            if (string.IsNullOrWhiteSpace(secret) || Encoding.UTF8.GetByteCount(secret) < 32)
            {
                throw new InvalidOperationException(
                    "JwtSettings:SecretKey is missing or shorter than 32 bytes. " +
                    "Set it with 'dotnet user-secrets set \"JwtSettings:SecretKey\" <value>' in Development, " +
                    "or the JwtSettings__SecretKey environment variable elsewhere.");
            }
            return new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret));
        }

        //file upload
        private static readonly Dictionary<string, byte[][]> AllowedImageSignatures = new(StringComparer.OrdinalIgnoreCase)
        {
            [".jpg"]  = new[] { new byte[] { 0xFF, 0xD8, 0xFF } },
            [".jpeg"] = new[] { new byte[] { 0xFF, 0xD8, 0xFF } },
            [".png"]  = new[] { new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A } },
            [".webp"] = new[] { "RIFF"u8.ToArray() }, // bytes 8-11 must also be "WEBP", checked below
        };

        /// <summary>
        /// Saves an uploaded profile image under <paramref name="storagePath"/> with a random file name.
        /// Only JPEG/PNG/WebP up to <see cref="MAX_UPLOAD_BYTES"/> are accepted, and the file content
        /// must match its extension. Returns the stored file name only (never the server path).
        /// Throws <see cref="InvalidDataException"/> with a client-safe message when the file is rejected.
        /// </summary>
        public static async Task<string> SaveFileAsync(IFormFile file, string storagePath)
        {
            if (file == null || file.Length == 0)
                throw new InvalidDataException("The uploaded file is empty.");

            if (file.Length > MAX_UPLOAD_BYTES)
                throw new InvalidDataException("The uploaded file is too large (max 2 MB).");

            var extension = Path.GetExtension(file.FileName);
            if (string.IsNullOrEmpty(extension) || !AllowedImageSignatures.TryGetValue(extension, out var signatures))
                throw new InvalidDataException("Only .jpg, .jpeg, .png and .webp images are allowed.");

            // Verify the file's magic bytes so a renamed script/HTML file is rejected.
            var header = new byte[12];
            int read;
            await using (var probe = file.OpenReadStream())
            {
                read = await probe.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false);
            }
            var matches = signatures.Any(sig => read >= sig.Length && header.AsSpan(0, sig.Length).SequenceEqual(sig));
            if (matches && extension.Equals(".webp", StringComparison.OrdinalIgnoreCase))
                matches = read >= 12 && header.AsSpan(8, 4).SequenceEqual("WEBP"u8);
            if (!matches)
                throw new InvalidDataException("The file content does not match its image type.");

            Directory.CreateDirectory(storagePath);

            // Server-generated name: the client's file name is never used in the path.
            var fileName = Guid.NewGuid().ToString("N") + extension.ToLowerInvariant();
            var filePath = Path.Combine(storagePath, fileName);

            await using (var stream = new FileStream(filePath, FileMode.CreateNew))
            {
                await file.CopyToAsync(stream);
            }
            return fileName;
        }

    }
}
