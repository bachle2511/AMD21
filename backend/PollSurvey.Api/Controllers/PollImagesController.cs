using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using PollSurvey.Api.Contracts.Polls;
using PollSurvey.Api.Data;
using PollSurvey.Api.Domain;
using PollSurvey.Api.Services;

namespace PollSurvey.Api.Controllers;

// Lives under /api/polls so it shares the same-origin and transport checks that
// Program.cs applies to every React endpoint.
[ApiController]
[Route(Route)]
public sealed class PollImagesController(PollSurveyDbContext dbContext, TimeProvider timeProvider) : ControllerBase
{
    public const string Route = "/api/polls/images";
    public const string UploadRateLimitPolicy = "poll-image-upload";

    [HttpPost]
    [EnableRateLimiting(UploadRateLimitPolicy)]
    [RequestSizeLimit(UploadedImage.MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = UploadedImage.MaxRequestBytes)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Upload(IFormFile? file, CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
        {
            return Error(StatusCodes.Status400BadRequest, "Chọn một file ảnh để tải lên.");
        }

        if (file.Length > UploadedImage.MaxBytes)
        {
            return Error(StatusCodes.Status400BadRequest, "Ảnh tối đa 1 MB.");
        }

        byte[] data;
        await using (var stream = file.OpenReadStream())
        using (var buffer = new MemoryStream())
        {
            await stream.CopyToAsync(buffer, cancellationToken);
            data = buffer.ToArray();
        }

        // Trust the file's bytes, not its name or the Content-Type the browser sent.
        var contentType = ImageSignature.Detect(data);
        if (contentType is null || data.Length > UploadedImage.MaxBytes)
        {
            return Error(StatusCodes.Status400BadRequest, "Chỉ nhận ảnh PNG, JPEG hoặc WebP, tối đa 1 MB.");
        }

        var image = new UploadedImage
        {
            Id = Guid.NewGuid(),
            ContentType = contentType,
            Data = data,
            CreatedAtUtc = PollLifecycle.TruncateToMilliseconds(timeProvider.GetUtcNow().UtcDateTime)
        };
        dbContext.UploadedImages.Add(image);
        await dbContext.SaveChangesAsync(cancellationToken);

        return Created(image.Path, new UploadedImageResponse(image.Path));
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken)
    {
        var image = await dbContext.UploadedImages
            .AsNoTracking()
            .Where(candidate => candidate.Id == id)
            .Select(candidate => new { candidate.ContentType, candidate.Data })
            .SingleOrDefaultAsync(cancellationToken);
        if (image is null)
        {
            return Error(StatusCodes.Status404NotFound, "Không tìm thấy ảnh.");
        }

        // An uploaded image never changes, so browsers may cache it for a long time.
        Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(image.Data, image.ContentType);
    }

    private ObjectResult Error(int status, string message) =>
        StatusCode(status, new FrontendPollError(message));
}
