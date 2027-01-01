using FastEndpoints;
using Microsoft.AspNetCore.Http.Features;

namespace HOAManagementCompany.Features.Board.Homes;

public sealed record ImportResult(int Added);

/// <summary>Reads the one file of an import request. The file is never stored.</summary>
internal static class ImportFile
{
    // The multipart headers and boundaries around a file that is itself within the limit.
    private const long OverheadBytes = 64 * 1024;

    public static async Task<(string Name, string Text)> ReadAsync(HttpContext ctx, CancellationToken ct)
    {
        if (ctx.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size)
            size.MaxRequestBodySize = HomeImport.MaxBytes + OverheadBytes;
        try
        {
            var file = ctx.Request.HasFormContentType ? (await ctx.Request.ReadFormAsync(ct)).Files.GetFile("file") : null;
            if (file is null)
                throw HomeImport.Refused("Choose a CSV file.");
            var name = Path.GetFileName(file.FileName);
            if (!name.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
                throw HomeImport.Refused("This isn't a CSV file. In your spreadsheet, save it as CSV and choose that file.");
            if (file.Length > HomeImport.MaxBytes)
                throw HomeImport.Refused("The file is larger than 2 MB. Split it into smaller files.");
            using var bytes = new MemoryStream();
            await file.CopyToAsync(bytes, ct);
            return (name, HomeImport.Decode(bytes.ToArray()));
        }
        catch (Exception ex) when (ex is BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge } or InvalidDataException)
        {
            throw HomeImport.Refused("The file is larger than 2 MB. Split it into smaller files.");
        }
    }
}

/// <summary>POST /communities/{communityId}/homes/import/check — what the file would add, or what is wrong with it. Saves nothing.</summary>
public class HomeImportCheckEndpoint(HomeService homes, ICommunityScopeResolver scope) : EndpointWithoutRequest<ImportCheck>
{
    public override void Configure()
    {
        Post("/communities/{communityId:guid}/homes/import/check");
        AllowFileUploads(dontAutoBindFormData: true);
        Description(x => x.WithName("CheckHomesFile").WithTags("Community settings").RequireRateLimiting("board-writes"));
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        var communityId = Route<Guid>("communityId");
        // Decided before the body is read, so an unauthorized upload costs nothing.
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, communityId, CommunityCapability.ManageHomes, ScopeOperation.Write, ct), ct))
            return;
        var (name, text) = await ImportFile.ReadAsync(HttpContext, ct);
        await SendOkAsync(await homes.CheckImportAsync(communityId, name, text, ct), ct);
    }
}

/// <summary>POST /communities/{communityId}/homes/import — checks the same file again and saves every home, or none.</summary>
public class HomeImportEndpoint(HomeService homes, ICommunityScopeResolver scope) : EndpointWithoutRequest<ImportResult>
{
    public override void Configure()
    {
        Post("/communities/{communityId:guid}/homes/import");
        AllowFileUploads(dontAutoBindFormData: true);
        Description(x => x.WithName("ImportHomes").WithTags("Community settings").RequireRateLimiting("board-writes"));
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        BoardHttp.NoStore(HttpContext);
        var communityId = Route<Guid>("communityId");
        if (await BoardHttp.SendDecisionAsync(HttpContext, await scope.DecideAsync(User, communityId, CommunityCapability.ManageHomes, ScopeOperation.Write, ct), ct))
            return;
        var (name, text) = await ImportFile.ReadAsync(HttpContext, ct);
        await SendAsync(new ImportResult(await homes.ImportAsync(User, communityId, name, text, ct)), StatusCodes.Status201Created, ct);
    }
}
