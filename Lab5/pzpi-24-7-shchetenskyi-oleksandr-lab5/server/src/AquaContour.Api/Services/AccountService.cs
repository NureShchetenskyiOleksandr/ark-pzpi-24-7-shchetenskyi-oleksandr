using AquaContour.Api.Contracts;
using AquaContour.Api.Data;
using AquaContour.Api.Domain;
using AquaContour.Api.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace AquaContour.Api.Services;

/// <summary>Реєстрація, вхід і керування користувачами організації.</summary>
public class AccountService(
    AppDbContext db,
    CurrentUser currentUser,
    TokenService tokens,
    IPasswordHasher<User> hasher,
    AuditTrail audit)
{
    public async Task<TokenResponse> RegisterAsync(RegisterRequest request)
    {
        var organization = new Organization
        {
            Id = Guid.NewGuid(),
            Name = request.OrganizationName,
            CreatedAt = DateTimeOffset.UtcNow
        };
        var admin = await CreateEntityAsync(organization.Id, new CreateUserRequest(
            request.Email, request.Password, request.FullName, UserRole.Administrator));

        db.Organizations.Add(organization);
        db.Users.Add(admin);
        await db.SaveChangesAsync();
        return IssueToken(admin);
    }

    public async Task<TokenResponse> LoginAsync(LoginRequest request)
    {
        var email = Normalize(request.Email);
        var user = await db.Users.SingleOrDefaultAsync(
            item => item.Email == email && item.IsActive && !item.IsBlocked);

        var isValid = user is not null && hasher.VerifyHashedPassword(
            user, user.PasswordHash, request.Password) != PasswordVerificationResult.Failed;
        return isValid
            ? IssueToken(user!)
            : throw ApiException.Unauthorized("Wrong e-mail or password.");
    }

    public Task<List<UserResponse>> ListAsync() =>
        OrganizationUsers().OrderBy(user => user.FullName)
            .Select(user => new UserResponse(user.Id, user.Email, user.FullName,
                user.Role, user.Language, user.IsActive, user.IsBlocked))
            .ToListAsync();

    public async Task<UserResponse> GetAsync(Guid id) => ToResponse(await FindAsync(id));

    public async Task<UserResponse> CreateAsync(CreateUserRequest request)
    {
        var user = await CreateEntityAsync(currentUser.OrganizationId, request);
        db.Users.Add(user);
        audit.Add("Create", nameof(User), user.Id);
        await db.SaveChangesAsync();
        return ToResponse(user);
    }

    public async Task<UserResponse> UpdateAsync(Guid id, UpdateUserRequest request)
    {
        var user = await FindAsync(id);
        if (id == currentUser.Id && request.Role != user.Role)
        {
            throw ApiException.Conflict("You cannot change your own role.");
        }

        user.FullName = request.FullName;
        user.Role = request.Role;
        user.Language = request.Language;
        audit.Add("Update", nameof(User), id);
        await db.SaveChangesAsync();
        return ToResponse(user);
    }

    /// <summary>
    /// Вилучення персональних даних (GDPR): запис знеособлюється, а посилання
    /// з історії команд і актів лишаються цілісними.
    /// </summary>
    public async Task DeleteAsync(Guid id)
    {
        if (id == currentUser.Id)
        {
            throw ApiException.Conflict("You cannot delete your own account.");
        }

        var user = await FindAsync(id);
        user.Email = $"deleted-{user.Id:N}@invalid";
        user.FullName = "Deleted user";
        user.PasswordHash = string.Empty;
        user.IsActive = false;
        audit.Add("Delete", nameof(User), id);
        await db.SaveChangesAsync();
    }

    /// <summary>Тимчасово забороняє або знову дозволяє вхід.</summary>
    public async Task<UserResponse> SetBlockedAsync(Guid id, bool blocked)
    {
        if (id == currentUser.Id)
        {
            throw ApiException.Conflict("You cannot block your own account.");
        }

        var user = await FindAsync(id);
        user.IsBlocked = blocked;
        audit.Add(blocked ? "Block" : "Unblock", nameof(User), id);
        await db.SaveChangesAsync();
        return ToResponse(user);
    }

    public async Task ResetPasswordAsync(Guid id, string password)
    {
        var user = await FindAsync(id);
        if (!user.IsActive)
        {
            throw ApiException.Conflict("User is deleted.");
        }

        user.PasswordHash = hasher.HashPassword(user, password);
        audit.Add("ResetPassword", nameof(User), id);
        await db.SaveChangesAsync();
    }

    private IQueryable<User> OrganizationUsers() =>
        db.Users.Where(user => user.OrganizationId == currentUser.OrganizationId);

    private async Task<User> FindAsync(Guid id) =>
        await OrganizationUsers().SingleOrDefaultAsync(user => user.Id == id)
        ?? throw ApiException.NotFound(nameof(User));

    private async Task<User> CreateEntityAsync(Guid organizationId, CreateUserRequest request)
    {
        var email = Normalize(request.Email);
        if (await db.Users.AnyAsync(user => user.Email == email))
        {
            throw ApiException.Conflict("E-mail is already registered.");
        }

        var user = new User
        {
            Id = Guid.NewGuid(),
            OrganizationId = organizationId,
            Email = email,
            FullName = request.FullName,
            Role = request.Role,
            Language = request.Language,
            CreatedAt = DateTimeOffset.UtcNow
        };
        user.PasswordHash = hasher.HashPassword(user, request.Password);
        return user;
    }

    private TokenResponse IssueToken(User user) =>
        new(tokens.Issue(user), (int)TokenService.Lifetime.TotalSeconds);

    private static string Normalize(string email) => email.Trim().ToLowerInvariant();

    private static UserResponse ToResponse(User user) => new(
        user.Id, user.Email, user.FullName, user.Role, user.Language, user.IsActive,
        user.IsBlocked);
}
