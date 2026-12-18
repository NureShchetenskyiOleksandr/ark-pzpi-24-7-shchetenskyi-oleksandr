using AquaContour.Api.Contracts;
using AquaContour.Api.Data;
using AquaContour.Api.Infrastructure;
using AquaContour.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AquaContour.Api.Controllers;

/// <summary>Реєстрація організації та вхід.</summary>
[ApiController, Route("api/v1/auth"), AllowAnonymous]
public class AuthController(AccountService accounts) : ControllerBase
{
    [HttpPost("register")]
    public async Task<ActionResult<TokenResponse>> Register(RegisterRequest request) =>
        StatusCode(201, await accounts.RegisterAsync(request));

    [HttpPost("login")]
    public Task<TokenResponse> Login(LoginRequest request) => accounts.LoginAsync(request);
}

/// <summary>Адміністрування користувачів.</summary>
[ApiController, Route("api/v1/users"), Authorize(Roles = Roles.Admin)]
public class UsersController(AccountService accounts) : ControllerBase
{
    [HttpGet]
    public Task<List<UserResponse>> List() => accounts.ListAsync();

    [HttpGet("{id:guid}")]
    public Task<UserResponse> Get(Guid id) => accounts.GetAsync(id);

    [HttpPost]
    public async Task<ActionResult<UserResponse>> Create(CreateUserRequest request)
    {
        var user = await accounts.CreateAsync(request);
        return CreatedAtAction(nameof(Get), new { id = user.Id }, user);
    }

    [HttpPut("{id:guid}")]
    public Task<UserResponse> Update(Guid id, UpdateUserRequest request) =>
        accounts.UpdateAsync(id, request);

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        await accounts.DeleteAsync(id);
        return NoContent();
    }
}

/// <summary>Перегляд журналу дій організації.</summary>
[ApiController, Route("api/v1/audit-log"), Authorize(Roles = Roles.Admin)]
public class AuditController(AppDbContext db, CurrentUser currentUser) : ControllerBase
{
    [HttpGet]
    public Task<List<AuditResponse>> List() => db.AuditLog
        .Where(entry => entry.User!.OrganizationId == currentUser.OrganizationId)
        .OrderByDescending(entry => entry.CreatedAt)
        .Take(200)
        .Select(entry => new AuditResponse(entry.Id, entry.UserId, entry.Action,
            entry.EntityName, entry.EntityId, entry.CreatedAt))
        .ToListAsync();
}
