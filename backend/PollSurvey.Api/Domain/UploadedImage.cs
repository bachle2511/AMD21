namespace PollSurvey.Api.Domain;

// An image uploaded by a poll creator for an answer option. The bytes are stored in
// SQL Server because the Render container file system is cleared on every deploy.
public sealed class UploadedImage
{
    public const int MaxBytes = 1024 * 1024;
    public const long MaxRequestBytes = 2 * 1024 * 1024;
    public const int ContentTypeMaxLength = 32;
    public const string PathPrefix = "/api/polls/images/";

    public Guid Id { get; init; }
    public required string ContentType { get; init; }
    public required byte[] Data { get; init; }
    public DateTime CreatedAtUtc { get; init; }

    public string Path => $"{PathPrefix}{Id:D}";
}
