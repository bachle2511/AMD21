namespace PollSurvey.Api.Contracts.Polls;

// Returned by POST /api/polls/images. The url is stored as the option's image link.
public sealed record UploadedImageResponse(string Url);
