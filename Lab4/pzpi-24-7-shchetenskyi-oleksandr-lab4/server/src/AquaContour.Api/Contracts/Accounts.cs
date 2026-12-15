using System.ComponentModel.DataAnnotations;
using AquaContour.Api.Domain;

namespace AquaContour.Api.Contracts;

public record RegisterRequest(
    [Required, StringLength(200)] string OrganizationName,
    [Required, EmailAddress] string Email,
    [Required, StringLength(100, MinimumLength = 8)] string Password,
    [Required, StringLength(200)] string FullName);

public record LoginRequest([Required] string Email, [Required] string Password);

public record TokenResponse(string AccessToken, int ExpiresInSeconds);

public record CreateUserRequest(
    [Required, EmailAddress] string Email,
    [Required, StringLength(100, MinimumLength = 8)] string Password,
    [Required, StringLength(200)] string FullName,
    [EnumDataType(typeof(UserRole))] UserRole Role,
    [RegularExpression("uk|en")] string Language = "uk");

public record UpdateUserRequest(
    [Required, StringLength(200)] string FullName,
    [EnumDataType(typeof(UserRole))] UserRole Role,
    [RegularExpression("uk|en")] string Language = "uk");

public record UserResponse(
    Guid Id, string Email, string FullName, UserRole Role, string Language, bool IsActive,
    bool IsBlocked);

public record AuditResponse(
    long Id, Guid UserId, string Action, string EntityName, Guid EntityId,
    DateTimeOffset CreatedAt);
