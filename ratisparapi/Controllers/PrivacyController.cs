using Microsoft.AspNetCore.Mvc;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Common;
using ratisparapi.Application.Features.Privacy;
using ratisparapi.Core.Exceptions;

namespace ratisparapi.Controllers;

/// <summary>GDPR self-service: data export and re-acceptance of updated terms. Account deletion is DELETE /users/me.</summary>
[Route(RoutePrefix + "/users/me")]
public sealed class PrivacyController(IDataExportService exports, ITermsService terms, IStorageService storage) : ApiControllerBase
{
    /// <summary>Request a copy of your data (JSON + your media) as a ZIP. Generated in the background; you are notified when ready.</summary>
    [HttpPost("export")]
    [ProducesResponseType(typeof(ApiResponse<DataExportDto>), StatusCodes.Status202Accepted)]
    public async Task<IActionResult> RequestExport(CancellationToken ct)
    {
        var export = await exports.RequestAsync(UserId, ct);
        return Accepted(ApiResponse.Ok(export, "Your export is being prepared."));
    }

    [HttpGet("export/{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse<DataExportDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetExport(Guid id, CancellationToken ct) => OkResponse(await exports.GetAsync(UserId, id, ct));

    [HttpGet("export/{id:guid}/download")]
    [Produces("application/zip")]
    public async Task<IActionResult> Download(Guid id, CancellationToken ct)
    {
        var file = await exports.GetDownloadAsync(UserId, id, ct);
        Response.Headers.CacheControl = "no-store";
        var local = storage.TryGetLocalPath(file.StorageKey);
        if (local is not null) return PhysicalFile(local, "application/zip", file.FileName, enableRangeProcessing: true);
        var redirect = await storage.GetPresignedUrlAsync(file.StorageKey, TimeSpan.FromMinutes(5), ct);
        if (redirect is not null) return Redirect(redirect);
        var stream = await storage.OpenReadAsync(file.StorageKey, ct) ?? throw new NotFoundException("Export not found.");
        return File(stream, "application/zip", file.FileName);
    }

    /// <summary>Accept the current terms of service and privacy policy (required after they change).</summary>
    [HttpPost("consents/accept-terms")]
    public async Task<IActionResult> AcceptTerms(AcceptTermsDto request, CancellationToken ct)
    {
        await terms.AcceptAsync(UserId, request, CurrentUser.Request, ct);
        return OkMessage("Thank you. The updated terms have been accepted.");
    }
}
