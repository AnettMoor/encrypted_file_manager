using System.ComponentModel.DataAnnotations;
using App.Domain.Identity;

namespace App.Domain.DTOs;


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
    
    public List<AppRefreshToken> RefreshTokens { get; set; } = default!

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
        [Required]
        [MinLength(1)]
        [StringLength(512)]
        public string Jwt { get; set; } = default!;

        [Required]
        [MinLength(1)]
        [StringLength(512)]
        public string RefreshToken { get; set; } = default!;
    }
}