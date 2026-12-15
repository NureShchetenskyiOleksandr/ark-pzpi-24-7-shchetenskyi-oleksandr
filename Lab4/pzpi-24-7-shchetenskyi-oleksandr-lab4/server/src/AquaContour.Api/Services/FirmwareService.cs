using System.Security.Cryptography;
using AquaContour.Api.Contracts;
using AquaContour.Api.Data;
using AquaContour.Api.Domain;
using AquaContour.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AquaContour.Api.Services;

/// <summary>Випуски мікропрограми та конфігурація, яку отримує IoT-клієнт.</summary>
public class FirmwareService(
    AppDbContext db, SettingsService settings, CurrentUser currentUser, AuditTrail audit)
{
    private const int MaxImageBytes = 4 * 1024 * 1024;

    public async Task<List<FirmwareReleaseResponse>> ListAsync()
    {
        var releases = await Owned().AsNoTracking().ToListAsync();
        return releases.OrderByDescending(item => ParseVersion(item.Version))
            .Select(ToResponse).ToList();
    }

    public async Task<FirmwareReleaseResponse> UploadAsync(FirmwareUploadRequest request)
    {
        var version = ParseVersion(request.Version)
            ?? throw ApiException.BadRequest("Version must look like 1.2.3.");
        byte[] image;
        try
        {
            image = Convert.FromBase64String(request.ImageBase64);
        }
        catch (FormatException)
        {
            throw ApiException.BadRequest("Image must be Base64.");
        }

        if (image.Length is 0 or > MaxImageBytes)
        {
            throw ApiException.BadRequest("Image size must be between 1 byte and 4 MiB.");
        }

        var normalized = version.ToString(3);
        if (await Owned().AnyAsync(item => item.Version == normalized))
        {
            throw ApiException.Conflict("This version has already been uploaded.");
        }

        var release = new FirmwareRelease
        {
            OrganizationId = currentUser.OrganizationId,
            Version = normalized,
            Sha256 = Convert.ToHexString(SHA256.HashData(image)).ToLowerInvariant(),
            SizeBytes = image.Length,
            Image = image,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.FirmwareReleases.Add(release);
        audit.Add("Upload", nameof(FirmwareRelease), release.Id);
        await db.SaveChangesAsync();
        return ToResponse(release);
    }

    public async Task<FirmwareReleaseResponse> SetActiveAsync(Guid id, bool isActive)
    {
        var release = await Owned().SingleOrDefaultAsync(item => item.Id == id)
            ?? throw ApiException.NotFound(nameof(FirmwareRelease));
        release.IsActive = isActive;
        audit.Add(isActive ? "Activate" : "Withdraw", nameof(FirmwareRelease), id);
        await db.SaveChangesAsync();
        return ToResponse(release);
    }

    /// <summary>
    /// Налаштування контуру для контролера та, за наявності новішого випуску,
    /// відомості про оновлення. Версію пристрою запам'ятовує для адміністратора.
    /// </summary>
    public async Task<DeviceConfigResponse> BuildConfigAsync(
        Controller controller, string? reportedVersion)
    {
        var circuit = controller.Circuit!;
        var organizationId = await db.Circuits.Where(item => item.Id == circuit.Id)
            .Select(item => item.WaterObject!.OrganizationId).SingleAsync();
        var options = await settings.GetAsync(organizationId);

        var current = ParseVersion(reportedVersion);
        controller.FirmwareVersion = current?.ToString(3) ?? controller.FirmwareVersion;
        await db.SaveChangesAsync();

        var releases = await db.FirmwareReleases.AsNoTracking()
            .Where(item => item.OrganizationId == organizationId && item.IsActive)
            .Select(item => new { item.Version, item.Sha256, item.SizeBytes })
            .ToListAsync();
        var newest = releases.OrderByDescending(item => ParseVersion(item.Version)).FirstOrDefault();
        var update = newest is not null && current is not null
            && ParseVersion(newest.Version) > current
            ? new FirmwareOffer(newest.Version, newest.SizeBytes, newest.Sha256)
            : null;

        return new DeviceConfigResponse(
            circuit.Id, circuit.MinWaterLevelCm, circuit.MinFlowLpm, circuit.MaxRunMinutes,
            options.LevelHysteresisCm, options.FilterWindow, options.DryRunSeconds,
            options.CurrentDeviationPercent, circuit.BaselineCurrentA,
            options.CommandTtlSeconds, update);
    }

    /// <summary>Образ можна отримати лише для активного випуску організації контролера.</summary>
    public async Task<byte[]> DownloadAsync(Controller controller, string version)
    {
        var organizationId = await db.Circuits.Where(item => item.Id == controller.CircuitId)
            .Select(item => item.WaterObject!.OrganizationId).SingleAsync();
        var normalized = ParseVersion(version)?.ToString(3)
            ?? throw ApiException.BadRequest("Version must look like 1.2.3.");
        var image = await db.FirmwareReleases.AsNoTracking()
            .Where(item => item.OrganizationId == organizationId
                && item.Version == normalized && item.IsActive)
            .Select(item => item.Image).SingleOrDefaultAsync();
        return image ?? throw ApiException.NotFound(nameof(FirmwareRelease));
    }

    private IQueryable<FirmwareRelease> Owned() =>
        db.FirmwareReleases.Where(item => item.OrganizationId == currentUser.OrganizationId);

    private static Version? ParseVersion(string? text) =>
        text is not null && text.Count(symbol => symbol == '.') == 2
            && Version.TryParse(text, out var version) ? version : null;

    private static FirmwareReleaseResponse ToResponse(FirmwareRelease release) => new(
        release.Id, release.Version, release.SizeBytes, release.Sha256,
        release.IsActive, release.CreatedAt);
}
