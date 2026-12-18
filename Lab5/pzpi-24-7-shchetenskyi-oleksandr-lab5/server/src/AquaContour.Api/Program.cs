using System.Text.Json.Serialization;
using AquaContour.Api.Data;
using AquaContour.Api.Domain;
using AquaContour.Api.Infrastructure;
using AquaContour.Api.Services;
using AquaContour.Api.Services.Reports;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Default")));

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<CurrentUser>();
builder.Services.AddSingleton<TokenService>();
builder.Services.AddSingleton<IPasswordHasher<User>, PasswordHasher<User>>();
builder.Services.AddScoped<AuditTrail>();
builder.Services.AddScoped<AccountService>();
builder.Services.AddScoped<WaterObjectService>();
builder.Services.AddScoped<CircuitService>();
builder.Services.AddScoped<ScheduleService>();
builder.Services.AddScoped<CommandService>();
builder.Services.AddScoped<DeviceService>();
builder.Services.AddScoped<MaintenanceService>();

// Бізнес-логіка.
builder.Services.AddScoped<SettingsService>();
builder.Services.AddScoped<AlertPublisher>();
builder.Services.AddScoped<AlertService>();
builder.Services.AddScoped<ProtectionService>();
builder.Services.AddScoped<TelemetryAnalyzer>();
builder.Services.AddScoped<AnalyticsService>();
builder.Services.AddSingleton<IReportWriter, ClaudeReportWriter>();
builder.Services.AddSingleton<TemplateReportWriter>();
builder.Services.AddScoped<DraftService>();
builder.Services.AddScoped<MonitoringService>();
builder.Services.AddHostedService<MonitoringWorker>();

// Адміністрування.
builder.Services.AddScoped<DataTransferService>();
builder.Services.AddScoped<CertificateService>();
builder.Services.AddScoped<FirmwareService>();
builder.Services.AddScoped<SystemKeyFilter>();
var logBuffer = new LogBuffer();
builder.Services.AddSingleton(logBuffer);
builder.Logging.AddProvider(logBuffer);

builder.Services.AddControllers().AddJsonOptions(options =>
    options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false;
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = TokenUserValidator.ValidateAsync
        };
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = false,
            ValidateAudience = false,
            IssuerSigningKey = TokenService.CreateKey(builder.Configuration),
            RoleClaimType = "role"
        };
    });
builder.Services.AddAuthorization();

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo { Title = "AquaContour API", Version = "v1" });
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT"
    });
    options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
    {
        [new OpenApiSecuritySchemeReference("Bearer", document)] = []
    });
});

var app = builder.Build();

// Схема БД оновлюється міграціями під час запуску.
using (var scope = app.Services.CreateScope())
{
    await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
}

app.UseExceptionHandler();
app.UseSwagger();
app.UseSwaggerUI();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.Run();

/// <summary>Потрібен інтеграційним тестам для запуску застосунку.</summary>
public partial class Program;
