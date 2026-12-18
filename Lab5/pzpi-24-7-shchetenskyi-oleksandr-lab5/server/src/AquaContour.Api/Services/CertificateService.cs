using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using AquaContour.Api.Contracts;
using AquaContour.Api.Data;
using AquaContour.Api.Domain;
using AquaContour.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AquaContour.Api.Services;

/// <summary>Реєстр сертифікатів: реєстрація, контроль строку, відкликання.</summary>
public class CertificateService(AppDbContext db, CurrentUser currentUser, AuditTrail audit)
{
    private static readonly TimeSpan WarningPeriod = TimeSpan.FromDays(30);

    public async Task<List<CertificateResponse>> ListAsync()
    {
        var items = await Owned().AsNoTracking()
            .OrderBy(item => item.NotAfter).ToListAsync();
        return items.ConvertAll(ToResponse);
    }

    public async Task<CertificateResponse> RegisterAsync(Contracts.CertificateRequest request)
    {
        // Приватний ключ сервер не приймає та не зберігає.
        if (request.Pem.Contains("PRIVATE KEY"))
        {
            throw ApiException.BadRequest("Send the certificate without a private key.");
        }

        using var parsed = Parse(request.Pem);
        var certificate = new Certificate
        {
            Id = Guid.NewGuid(),
            OrganizationId = currentUser.OrganizationId,
            Name = request.Name,
            Subject = parsed.Subject,
            Thumbprint = parsed.GetCertHashString(HashAlgorithmName.SHA256),
            NotBefore = parsed.NotBefore.ToUniversalTime(),
            NotAfter = parsed.NotAfter.ToUniversalTime()
        };
        db.Certificates.Add(certificate);
        audit.Add("Register", nameof(Certificate), certificate.Id);
        await db.SaveChangesAsync();
        return ToResponse(certificate);
    }

    public async Task<CertificateResponse> RevokeAsync(Guid id)
    {
        var certificate = await Owned().SingleOrDefaultAsync(item => item.Id == id)
            ?? throw ApiException.NotFound(nameof(Certificate));
        certificate.RevokedAt ??= DateTimeOffset.UtcNow;
        audit.Add("Revoke", nameof(Certificate), id);
        await db.SaveChangesAsync();
        return ToResponse(certificate);
    }

    private static X509Certificate2 Parse(string pem)
    {
        try
        {
            return X509Certificate2.CreateFromPem(pem);
        }
        catch (Exception exception)
            when (exception is CryptographicException or ArgumentException)
        {
            throw ApiException.BadRequest("Invalid PEM certificate.");
        }
    }

    private IQueryable<Certificate> Owned() => db.Certificates.Where(
        item => item.OrganizationId == currentUser.OrganizationId);

    private static CertificateResponse ToResponse(Certificate item)
    {
        var now = DateTimeOffset.UtcNow;
        var state = item.RevokedAt is not null ? "Revoked"
            : item.NotAfter <= now ? "Expired"
            : item.NotAfter - now <= WarningPeriod ? "ExpiresSoon"
            : "Valid";
        return new CertificateResponse(item.Id, item.Name, item.Subject, item.Thumbprint,
            item.NotBefore, item.NotAfter, state);
    }
}
