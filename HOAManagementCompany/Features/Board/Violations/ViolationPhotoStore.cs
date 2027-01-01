using HOAManagementCompany.Domain.Entities;
using HOAManagementCompany.Features.Auth;
using HOAManagementCompany.Features.Company;
using HOAManagementCompany.Features.Property.Architectural;
using HOAManagementCompany.Infrastructure.Persistence;
using HOAManagementCompany.Infrastructure.Storage;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace HOAManagementCompany.Features.Board.Violations;

public sealed record CheckedPhoto(byte[] Bytes, string ContentType);

// <!-- REPOWISE:START domain=violations -->
// Photos of violations (041 FR-006, FR-007): reads them from the request, judges them by their bytes, keeps them
// in private storage and reads them back. Photos are stored before the database transaction, so that no lock
// waits for storage, and whatever the transaction didn't keep is deleted afterwards.
// <!-- REPOWISE:END -->
public sealed class ViolationPhotoStore(ApplicationDbContext db, IDocumentStorage storage, ILogger<ViolationPhotoStore> logger)
{
    public const int MaxPhotoBytes = 10 * 1024 * 1024;
    public const int MaxRequestBytes = 25 * 1024 * 1024;
    private const int FormOverheadBytes = 1024 * 1024;

    /// <summary>The form of a request with photos. Call it only after the caller was authorized.</summary>
    public static async Task<IFormCollection> ReadFormAsync(HttpContext ctx, CancellationToken ct)
    {
        if (ctx.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size)
            size.MaxRequestBodySize = MaxRequestBytes + FormOverheadBytes;
        if (!ctx.Request.HasFormContentType)
            throw new DomainException("VALIDATION_ERROR", "Send this as form data.", StatusCodes.Status422UnprocessableEntity);
        try
        {
            return await ctx.Request.ReadFormAsync(ct);
        }
        catch (Exception ex) when (ex is BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge } or InvalidDataException)
        {
            throw CompanyErrors.Validation(TooMuch);
        }
    }

    private static readonly CompanyErrors.FieldError TooMuch = new("photos", "These photos are too large together. Send at most 25 MB at once.");

    /// <summary>Reads and checks the files named <c>photos</c>. Adds at most one problem, and then returns nothing.</summary>
    public static async Task<IReadOnlyList<CheckedPhoto>> CheckAsync(IFormCollection form, int max, List<CompanyErrors.FieldError> errors, CancellationToken ct)
    {
        var files = form.Files.GetFiles("photos");
        var problem = files.Count > max ? new CompanyErrors.FieldError("photos", $"Add at most {max} photos.")
            : files.FirstOrDefault(f => f.Length > MaxPhotoBytes) is { } large ? new("photos", $"“{Name(large)}” is larger than 10 MB.")
            : files.Sum(f => f.Length) > MaxRequestBytes ? TooMuch : null;
        var photos = new List<CheckedPhoto>();
        foreach (var file in problem is null ? files : [])
        {
            using var buffer = new MemoryStream((int)file.Length);
            await file.CopyToAsync(buffer, ct);
            var bytes = buffer.ToArray();
            var type = ArcAttachmentValidator.Sniff(bytes.AsSpan(0, Math.Min(bytes.Length, ArcAttachmentValidator.HeaderLength)));
            if (type is not ("image/jpeg" or "image/png"))
            {
                problem = new("photos", $"“{Name(file)}” isn't a JPG or PNG photo.");
                break;
            }
            photos.Add(new CheckedPhoto(bytes, type));
        }
        if (problem is null) return photos;
        errors.Add(problem);
        return [];
    }

    /// <summary>
    /// Stores the photos, runs <paramref name="save"/> with a row for each, and deletes those no saved row points to:
    /// all of them if it failed, or if the same request had been saved before.
    /// </summary>
    public async Task<T> SaveWithAsync<T>(Guid communityId, Guid violationId, Guid eventId, IReadOnlyList<CheckedPhoto> photos,
        Func<Func<IEnumerable<ViolationPhoto>>, Task<T>> save, CancellationToken ct)
    {
        var keys = photos.Select(_ => Guid.NewGuid()).Select(id => (Id: id, Key: $"violations/{communityId}/{violationId}/{id}")).ToList();
        try
        {
            for (var i = 0; i < photos.Count; i++)
                await UploadAsync(keys[i].Key, photos[i], ct);
            // New objects each time, because the lock can run its body again.
            return await save(() => photos.Select((p, i) => new ViolationPhoto
            {
                Id = keys[i].Id, ViolationId = violationId, EventId = eventId, Position = i, ContentType = p.ContentType,
                SizeBytes = p.Bytes.LongLength, StorageKey = keys[i].Key,
            }));
        }
        finally
        {
            await DeleteUnusedAsync(keys);
        }
    }

    private async Task UploadAsync(string key, CheckedPhoto photo, CancellationToken ct)
    {
        try
        {
            await storage.UploadAsync(key, photo.Bytes, photo.ContentType, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "ViolationPhotoUploadFailed: object storage rejected a photo");
            throw new DomainException("STORAGE_UNAVAILABLE", "Photos can't be saved right now. Nothing was saved. Try again in a few minutes.",
                StatusCodes.Status503ServiceUnavailable);
        }
    }

    /// <summary>Never throws: a photo that is left behind is private and harmless, and the caller's outcome stands.</summary>
    private async Task DeleteUnusedAsync(List<(Guid Id, string Key)> keys)
    {
        if (keys.Count == 0) return;
        try
        {
            var ids = keys.Select(k => k.Id).ToList();
            var kept = await db.ViolationPhotos.AsNoTracking().Where(p => ids.Contains(p.Id)).Select(p => p.Id).ToListAsync(CancellationToken.None);
            foreach (var (id, key) in keys.Where(k => !kept.Contains(k.Id)))
                await storage.DeleteAsync(key, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "ViolationPhotoCleanupFailed: {Count} photos may be left in storage", keys.Count);
        }
    }

    /// <summary>Sends one image. The caller checked that this person may see the violation.</summary>
    public async Task SendAsync(HttpContext ctx, string actorId, Guid violationId, Guid photoId, DateTimeOffset now, Func<DomainException> refusal, CancellationToken ct)
    {
        var photo = await db.ViolationPhotos.AsNoTracking().FirstOrDefaultAsync(p => p.Id == photoId && p.ViolationId == violationId, ct) ?? throw refusal();
        CompanyLog.ViolationPhotoAccess(logger, actorId, violationId, photoId, now);
        var bytes = await storage.DownloadAsync(photo.StorageKey, ct)
            ?? throw new DomainException("PHOTO_UNAVAILABLE", "This photo couldn't be loaded.", StatusCodes.Status404NotFound);
        ctx.Response.Headers.XContentTypeOptions = "nosniff";
        ctx.Response.ContentType = photo.ContentType;
        ctx.Response.ContentLength = bytes.Length;
        await ctx.Response.Body.WriteAsync(bytes, ct);
    }

    private static string Name(IFormFile file)
    {
        var name = Path.GetFileName(file.FileName);
        return name.Length > 80 ? name[..80] + "…" : name;
    }
}
