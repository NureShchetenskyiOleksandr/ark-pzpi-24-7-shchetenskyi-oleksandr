using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using AquaContour.Api.Contracts;
using AquaContour.Api.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace AquaContour.Tests;

/// <summary>Запускає API у пам'яті поверх тестової бази PostgreSQL.</summary>
public class ApiFixture : WebApplicationFactory<Program>
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public const string SystemKey = "test-system-key-0123456789";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        var database = Environment.GetEnvironmentVariable("TEST_DATABASE")
            ?? throw new InvalidOperationException("Set TEST_DATABASE.");
        builder.UseSetting("ConnectionStrings:Default", database);
        builder.UseSetting("Jwt:Secret", "test-only-secret-0123456789abcdef0123");
        builder.UseSetting("System:AdminKey", SystemKey);
        // Фоновий моніторинг тести запускають самі, коли це потрібно.
        builder.UseSetting("Monitoring:IntervalSeconds", "0");
        builder.UseSetting("ANTHROPIC_API_KEY", "");
    }

    /// <summary>Реєструє нову організацію та повертає клієнта її адміністратора.</summary>
    public async Task<HttpClient> CreateAdminAsync()
    {
        var client = CreateClient();
        var response = await client.PostAsJsonAsync("/api/v1/auth/register",
            new RegisterRequest("Test", $"{Guid.NewGuid():N}@example.com",
                "Passw0rd!123", "Test Admin"));
        var token = await ReadAsync<TokenResponse>(response);
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", token.AccessToken);
        return client;
    }

    public static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}: {body}");
        return JsonSerializer.Deserialize<T>(body, Json)!;
    }

    /// <summary>Створює об'єкт і контур; за потреби прив'язує контролер.</summary>
    public async Task<(HttpClient Admin, Guid ObjectId, Guid CircuitId, string Key)>
        CreateCircuitAsync()
    {
        var admin = await CreateAdminAsync();
        var item = await ReadAsync<WaterObjectResponse>(await admin.PostAsJsonAsync(
            "/api/v1/objects", new WaterObjectRequest("Pool", WaterObjectType.Pool,
                "Kharkiv", "Europe/Kyiv", UnitSystem.Metric), Json));
        var circuit = await ReadAsync<CircuitResponse>(await admin.PostAsJsonAsync(
            $"/api/v1/objects/{item.Id}/circuits", new CircuitRequest("Main", 20, 10, 120)));
        var controller = await ReadAsync<ControllerResponse>(await admin.PutAsJsonAsync(
            $"/api/v1/circuits/{circuit.Id}/controller",
            new ControllerRequest($"ESP-{Guid.NewGuid():N}")));
        return (admin, item.Id, circuit.Id, controller.DeviceKey);
    }

    public HttpClient CreateDevice(string key)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add("X-Device-Key", key);
        return client;
    }
}

/// <summary>Один сервер на всі інтеграційні тести: міграції виконуються один раз.</summary>
[CollectionDefinition(Name)]
public class ApiCollection : ICollectionFixture<ApiFixture>
{
    public const string Name = "api";
}
