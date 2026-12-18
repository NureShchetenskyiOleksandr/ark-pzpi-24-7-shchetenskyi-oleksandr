using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using AquaContour.Api.Data;
using AquaContour.Api.Domain;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace AquaContour.Api.Infrastructure;

/// <summary>Переліки ролей для атрибутів авторизації.</summary>
public static class Roles
{
    public const string Admin = nameof(UserRole.Administrator);
    public const string Managers = Admin + "," + nameof(UserRole.Operator);
    public const string Staff = Managers + "," + nameof(UserRole.Technician);
}

/// <summary>Дані поточного користувача з токена доступу.</summary>
public class CurrentUser(IHttpContextAccessor accessor)
{
    public Guid Id => ReadGuid(JwtRegisteredClaimNames.Sub);
    public Guid OrganizationId => ReadGuid("org");

    private Guid ReadGuid(string claimType)
    {
        var value = accessor.HttpContext?.User.FindFirstValue(claimType);
        return Guid.TryParse(value, out var id)
            ? id
            : throw ApiException.Unauthorized("Access token is invalid.");
    }
}

/// <summary>Випуск JWT-токенів доступу.</summary>
public class TokenService(IConfiguration configuration)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(8);

    public static SymmetricSecurityKey CreateKey(IConfiguration configuration)
    {
        var secret = configuration["Jwt:Secret"];
        return secret is { Length: >= 32 }
            ? new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret))
            : throw new InvalidOperationException("Jwt:Secret must be 32+ characters.");
    }

    public string Issue(User user)
    {
        Claim[] claims =
        [
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new("org", user.OrganizationId.ToString()),
            new("role", user.Role.ToString())
        ];
        var token = new JwtSecurityToken(
            claims: claims,
            expires: DateTime.UtcNow.Add(Lifetime),
            signingCredentials: new SigningCredentials(
                CreateKey(configuration), SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}

/// <summary>Відхиляє токени вилучених користувачів і токени зі старою роллю.</summary>
public static class TokenUserValidator
{
    public static async Task ValidateAsync(TokenValidatedContext context)
    {
        var db = context.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
        var subject = context.Principal?.FindFirstValue(JwtRegisteredClaimNames.Sub);
        var roleName = context.Principal?.FindFirstValue("role");

        var isActual = Guid.TryParse(subject, out var id)
            && Enum.TryParse<UserRole>(roleName, out var role)
            && await db.Users.AnyAsync(
                user => user.Id == id && user.IsActive && !user.IsBlocked
                    && user.Role == role);
        if (!isActual)
        {
            context.Fail("User is no longer active.");
        }
    }
}

/// <summary>Генерація та хешування ключів IoT-пристроїв.</summary>
public static class DeviceKey
{
    public const string Header = "X-Device-Key";

    public static string Generate() =>
        Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    public static string Hash(string key) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
}
