using System.Net;
using System.Net.Http.Json;
using AquaContour.Api.Contracts;
using AquaContour.Api.Domain;
using static AquaContour.Tests.ApiFixture;

namespace AquaContour.Tests;

/// <summary>Фотографії до сервісних завдань.</summary>
[Collection(ApiCollection.Name)]
public class PhotoTests(ApiFixture api)
{
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4, 5, 6];

    private async Task<(HttpClient Admin, Guid TaskId)> CreateTaskAsync()
    {
        var (admin, objectId, _, _) = await api.CreateCircuitAsync();
        var task = await ReadAsync<ServiceTaskResponse>(await admin.PostAsJsonAsync(
            "/api/v1/service-tasks",
            new ServiceTaskRequest(objectId, "Обхід", DateOnly.FromDateTime(DateTime.UtcNow), null,
                ServiceTaskStatus.Planned), Json));
        return (admin, task.Id);
    }

    private static PhotoUploadRequest Photo(Guid? id = null, string type = "image/jpeg",
        byte[]? data = null) =>
        new(id ?? Guid.NewGuid(), type, DateTimeOffset.UtcNow, Convert.ToBase64String(data ?? Jpeg));

    [Fact]
    public async Task Photo_IsStoredOnce_AndCanBeDownloaded()
    {
        var (admin, taskId) = await CreateTaskAsync();
        var request = Photo();

        var first = await admin.PostAsJsonAsync($"/api/v1/service-tasks/{taskId}/photos", request);
        var second = await admin.PostAsJsonAsync($"/api/v1/service-tasks/{taskId}/photos", request);
        var list = await ReadAsync<List<PhotoResponse>>(
            await admin.GetAsync($"/api/v1/service-tasks/{taskId}/photos"));
        var file = await admin.GetAsync($"/api/v1/photos/{list.Single().Id}");

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(Jpeg, await file.Content.ReadAsByteArrayAsync());
        Assert.Equal("image/jpeg", file.Content.Headers.ContentType!.MediaType);
    }

    [Fact]
    public async Task Photo_RejectsWrongTypeFakeContentAndBadBase64()
    {
        var (admin, taskId) = await CreateTaskAsync();
        var url = $"/api/v1/service-tasks/{taskId}/photos";

        var gif = await admin.PostAsJsonAsync(url, Photo(type: "image/gif"));
        var fake = await admin.PostAsJsonAsync(url, Photo(data: [1, 2, 3, 4, 5]));
        var bad = await admin.PostAsJsonAsync(url, new PhotoUploadRequest(
            Guid.NewGuid(), "image/jpeg", DateTimeOffset.UtcNow, "not base64!"));

        Assert.Equal(HttpStatusCode.BadRequest, gif.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, fake.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    [Fact]
    public async Task ForeignOrganization_CannotSeeOrDownloadPhoto()
    {
        var (admin, taskId) = await CreateTaskAsync();
        var stored = await ReadAsync<PhotoResponse>(
            await admin.PostAsJsonAsync($"/api/v1/service-tasks/{taskId}/photos", Photo()));
        var stranger = await api.CreateAdminAsync();

        var file = await stranger.GetAsync($"/api/v1/photos/{stored.Id}");
        var list = await stranger.GetAsync($"/api/v1/service-tasks/{taskId}/photos");

        Assert.Equal(HttpStatusCode.NotFound, file.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, list.StatusCode);
    }
}
