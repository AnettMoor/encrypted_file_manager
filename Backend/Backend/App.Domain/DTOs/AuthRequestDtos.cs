using System.ComponentModel.DataAnnotations;

namespace App.Domain.DTOs;

/// <summary>
/// Request DTO for user registration with validation attributes.
/// </summary>
public class RegisterRequestDto
{
    [Required]
    [EmailAddress]
    [StringLength(256)]
    public string Email { get; set; } = default!;

    [Required]
    [MinLength(1)]
    [StringLength(128)]
    public string Password { get; set; } = default!;

    [Required]
    [MinLength(1)]
    [StringLength(64)]
    public string FirstName { get; set; } = default!;

    [Required]
    [MinLength(1)]
    [StringLength(64)]
    public string LastName { get; set; } = default!;
}

/// <summary>
/// Request DTO for user login with validation attributes.
/// </summary>
public class LoginRequestDto
{
    [Required]
    [EmailAddress]
    [StringLength(256)]
    public string Email { get; set; } = default!;

    [Required]
    [MinLength(1)]
    [StringLength(128)]
    public string Password { get; set; } = default!;
}

/// <summary>
/// Request DTO for token refresh with validation attributes.
/// </summary>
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