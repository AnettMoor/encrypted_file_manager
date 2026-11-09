using System.ComponentModel.DataAnnotations;

namespace App.Application.DTOs;

// Request DTO for user registration with validation attributes.
public class RegisterRequestDto
{
    [Required]
    [MinLength(1)]
    [StringLength(256)]
    public string Username { get; set; } = default!;

    [Required]
    [MinLength(8)]
    [StringLength(128)]
    public string Password { get; set; } = default!;

// Request DTO for user login with validation attributes.
    public class LoginRequestDto
    {
        [Required]
        [MinLength(1)]
        [StringLength(256)]
        public string Username { get; set; } = default!;

        [Required]
        [MinLength(8)]
        [StringLength(128)]
        public string Password { get; set; } = default!;
    }


// Request DTO for token refresh with validation attributes.
    public class RefreshTokenRequestDto
    {
        // JWTs with identity + role claims exceed 512 chars; 4096 still bounds the input.
        [Required]
        [MinLength(1)]
        [StringLength(4096)]
        public string Jwt { get; set; } = default!;

        // Optional: the refresh token normally arrives in the HttpOnly cookie, and the
        // frontend sends an empty string here. Only used as a fallback when no cookie is present.
        [StringLength(512)]
        public string? RefreshToken { get; set; }
    }
}
