using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using PollSurvey.Api.Contracts.Polls;
using PollSurvey.Api.Domain;
using PollSurvey.Api.Security;
using PollSurvey.Api.Services;

namespace PollSurvey.Api.Controllers;

[ApiController]
[Route(FrontendPollsController.Route)]
[ApiExplorerSettings(IgnoreApi = false)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class FrontendPollsController(
    PollService polls,
    PollVotingService voting,
    PollAnalyticsService analytics,
    TimeProvider timeProvider) : ControllerBase
{
    public const string Route = "/api/polls";
    private static string CreatorCookieName(string code) =>
        $"{PollCreatorCredential.CookieName}-{PollCodeGenerator.Normalize(code) ?? code}";

    [HttpPost]
    public async Task<ActionResult<FrontendPollCreated>> Create(
        [FromBody] FrontendCreatePollRequest? request, CancellationToken cancellationToken)
    {
        if (request is null || !ModelState.IsValid ||
            !TryMapQuestionType(request.QuestionType, out var backendQuestionType))
        {
            return Error(StatusCodes.Status400BadRequest, "Câu hỏi hoặc loại bình chọn không hợp lệ.");
        }

        DateTimeOffset? expiresAt = request.ExpiresAtUtc;
        if (request.ExpiresInMinutes is int minutes)
        {
            if (minutes is < 1 or > 525600)
            {
                return Error(StatusCodes.Status400BadRequest, "Thời hạn phải từ 1 đến 525600 phút.");
            }

            try
            {
                expiresAt = timeProvider.GetUtcNow().AddMinutes(minutes);
            }
            catch (ArgumentOutOfRangeException)
            {
                return Error(StatusCodes.Status400BadRequest, "Thời hạn bình chọn không hợp lệ.");
            }
        }

        var canonicalRequest = new CreatePollRequest
        {
            Question = request.Question,
            QuestionType = backendQuestionType,
            Options = request.Options,
            OptionImageUrls = request.OptionImages,
            ExpiresAtUtc = expiresAt
        };
        var utcNow = timeProvider.GetUtcNow().UtcDateTime;
        var validationErrors = PollValidator.Validate(canonicalRequest, utcNow);
        if (validationErrors.Count > 0)
        {
            var message = validationErrors.Count == 1 && validationErrors.ContainsKey("optionImageUrls")
                ? "Ảnh không hợp lệ: chỉ nhận ảnh đã tải lên hoặc link https, mỗi đáp án tối đa một ảnh."
                : "Câu hỏi hoặc lựa chọn không hợp lệ.";
            return Error(StatusCodes.Status400BadRequest, message);
        }

        var (poll, credential) = await polls.CreateAsync(canonicalRequest, utcNow, cancellationToken);

        // The HttpOnly cookie is also sent to the SignalR hub. The hub validates it
        // against OwnerHash before adding this connection to the creator-only group.
        Response.Cookies.Append(CreatorCookieName(poll.Code), credential, new CookieOptions
        {
            HttpOnly = true,
            Secure = Request.IsHttps,
            SameSite = SameSiteMode.Lax,
            MaxAge = TimeSpan.FromDays(30),
            Path = "/"
        });

        var created = new FrontendPollCreated(
            poll.Code, credential, $"/poll/{poll.Code}", poll.Question);
        return Created($"{Route}/{poll.Code}", created);
    }

    [HttpGet("{code}")]
    public async Task<ActionResult<FrontendPollDetail>> GetByCode(string code, CancellationToken cancellationToken)
    {
        var poll = await polls.GetByCodeAsync(code, cancellationToken);
        if (poll is null)
        {
            return PollNotFound();
        }

        var isExpired = string.Equals(poll.CloseReason, "expired", StringComparison.Ordinal);

        // The voting page shows "N total votes cast", so include the current total.
        var snapshot = await voting.GetResultsAsync(code, cancellationToken);
        var totalVotes = snapshot is null
            ? 0L
            : snapshot.QuestionType == "openText" ? snapshot.ResponseCount ?? 0L : snapshot.TotalVotes;

        return Ok(new FrontendPollDetail(
            poll.Code,
            poll.Question,
            FrontendPollResults.ToFrontendStatus(poll.Status),
            // React expects ["Alpha", "Beta"]; position = optionIndex used when voting.
            poll.Options.OrderBy(option => option.OptionNumber).Select(option => option.Label).ToArray(),
            ToFrontendQuestionType(poll.QuestionType),
            poll.ExpiresAtUtc,
            poll.ClosedAtUtc,
            poll.CloseReason,
            isExpired,
            totalVotes,
            poll.Options.OrderBy(option => option.OptionNumber).Select(option => option.ImageUrl).ToArray()));
    }

    [HttpPost("{code}/vote")]
    public async Task<ActionResult<FrontendPollResults>> Vote(
        string code, [FromBody] FrontendVoteRequest? request, CancellationToken cancellationToken)
    {
        if (request is null || !ModelState.IsValid)
        {
            return InvalidVote();
        }

        var voterHash = HashVoterToken(request.VoterToken);
        if (voterHash is null)
        {
            return Error(StatusCodes.Status400BadRequest, "Phiên bình chọn không hợp lệ.");
        }

        if (request.OptionIndex is int index)
        {
            if (index is < 0 or >= PollOption.MaximumCount)
            {
                return InvalidVote();
            }

            var (outcome, _) = await voting.VoteAsync(code, (byte)(index + 1), voterHash, cancellationToken);
            return outcome switch
            {
                VoteOutcome.Accepted => await ReadResultsAsync(code, cancellationToken),
                VoteOutcome.InvalidOption => InvalidVote(),
                VoteOutcome.InvalidVoter => Error(StatusCodes.Status400BadRequest, "Phiên bình chọn không hợp lệ."),
                VoteOutcome.NotFound => PollNotFound(),
                VoteOutcome.Duplicate => Error(StatusCodes.Status409Conflict, "Bạn đã bỏ phiếu cho bình chọn này."),
                VoteOutcome.Closed => PollClosed(),
                VoteOutcome.IncompatibleQuestionType => Error(StatusCodes.Status409Conflict, "Loại bình chọn này không nhận phiếu theo lựa chọn."),
                _ => throw new InvalidOperationException("Unexpected vote outcome.")
            };
        }

        var textOutcome = await voting.SubmitOpenTextResponseAsync(
            code, request.TextResponse, voterHash, cancellationToken);
        return textOutcome switch
        {
            OpenTextSubmitOutcome.Accepted => await ReadResultsAsync(code, cancellationToken),
            OpenTextSubmitOutcome.InvalidAnswer => Error(StatusCodes.Status400BadRequest, "Câu trả lời cần từ 1 đến 1000 ký tự."),
            OpenTextSubmitOutcome.InvalidVoter => Error(StatusCodes.Status400BadRequest, "Phiên bình chọn không hợp lệ."),
            OpenTextSubmitOutcome.NotFound => PollNotFound(),
            OpenTextSubmitOutcome.Duplicate => Error(StatusCodes.Status409Conflict, "Bạn đã gửi câu trả lời cho bình chọn này."),
            OpenTextSubmitOutcome.Closed => PollClosed(),
            OpenTextSubmitOutcome.IncompatibleQuestionType => Error(StatusCodes.Status409Conflict, "Bình chọn này không nhận câu trả lời dạng văn bản."),
            _ => throw new InvalidOperationException("Unexpected open-text outcome.")
        };
    }

    [HttpGet("{code}/results")]
    public Task<ActionResult<FrontendPollResults>> GetResults(string code, CancellationToken cancellationToken) =>
        ReadResultsAsync(code, cancellationToken);

    [HttpPost("{code}/close")]
    public async Task<ActionResult<FrontendPollResults>> Close(
        string code, [FromBody] FrontendClosePollRequest? request, CancellationToken cancellationToken)
    {
        var credential = request?.CreatorSecret;
        if (string.IsNullOrWhiteSpace(credential))
        {
            return Error(StatusCodes.Status403Forbidden, "Chỉ người tạo mới có thể đóng bình chọn.");
        }

        var outcome = await voting.CloseAsync(code, credential, cancellationToken);
        if (outcome == CloseOutcome.Closed && !string.IsNullOrWhiteSpace(credential))
        {
            Response.Cookies.Append(CreatorCookieName(code), credential, new CookieOptions
            {
                HttpOnly = true,
                Secure = Request.IsHttps,
                SameSite = SameSiteMode.Lax,
                MaxAge = TimeSpan.FromDays(30),
                Path = "/"
            });
        }

        return outcome switch
        {
            CloseOutcome.Closed => await ReadResultsAsync(code, cancellationToken),
            CloseOutcome.MissingCredential or CloseOutcome.InvalidCredential =>
                Error(StatusCodes.Status403Forbidden, "Chỉ người tạo mới có thể đóng bình chọn."),
            CloseOutcome.NotFound => PollNotFound(),
            _ => throw new InvalidOperationException("Unexpected frontend closure outcome.")
        };
    }

    [HttpGet("{code}/analytics")]
    public async Task<IActionResult> GetAnalytics(
        string code, [FromQuery] string? from, [FromQuery] string? to, CancellationToken cancellationToken)
    {
        if (!AnalyticsTimeRange.TryCreate(from, to, timeProvider.GetUtcNow(), out var range))
        {
            return Error(StatusCodes.Status400BadRequest, "Dùng mốc ISO 8601 có múi giờ và khoảng thời gian tối đa 7 ngày.");
        }

        var result = await analytics.GetAnalyticsAsync(
            code, Request.Cookies[CreatorCookieName(code)], range, cancellationToken);
        return result.Outcome switch
        {
            AnalyticsOutcome.Found when result.Analytics is not null => Ok(result.Analytics),
            AnalyticsOutcome.MissingCredential => Error(StatusCodes.Status401Unauthorized, "Cần thông tin xác thực của người tạo bình chọn."),
            AnalyticsOutcome.InvalidCredential => Error(StatusCodes.Status403Forbidden, "Quyền người tạo không hợp lệ."),
            AnalyticsOutcome.NotFound => PollNotFound(),
            AnalyticsOutcome.IncompatibleQuestionType => Error(StatusCodes.Status409Conflict, "Thống kê không áp dụng cho bình chọn dạng văn bản."),
            _ => throw new InvalidOperationException("Unexpected analytics outcome.")
        };
    }

    private async Task<ActionResult<FrontendPollResults>> ReadResultsAsync(
        string code, CancellationToken cancellationToken)
    {
        var snapshot = await voting.GetResultsAsync(code, cancellationToken);
        if (snapshot is null)
        {
            return PollNotFound();
        }

        var credential = Request.Cookies[CreatorCookieName(code)];
        IReadOnlyList<FrontendTextResponse> textResponses = [];
        FrontendAnalytics? frontendAnalytics = null;
        var isCreator = false;

        if (!string.IsNullOrWhiteSpace(credential))
        {
            if (snapshot.QuestionType == "openText")
            {
                var privatePage = await voting.GetOpenTextResponsesAsync(
                    code, credential, 100, null, cancellationToken);
                if (privatePage.Outcome == OpenTextReadOutcome.Found && privatePage.Page is not null)
                {
                    isCreator = true;
                    textResponses = privatePage.Page.Items
                        .Select(item => new FrontendTextResponse(item.Answer, item.SubmittedAtUtc))
                        .ToArray();
                }
            }
            else
            {
                var now = timeProvider.GetUtcNow();
                if (AnalyticsTimeRange.TryCreate(null, null, now, out var range))
                {
                    var privateAnalytics = await analytics.GetAnalyticsAsync(code, credential, range, cancellationToken);
                    if (privateAnalytics.Outcome == AnalyticsOutcome.Found && privateAnalytics.Analytics is not null)
                    {
                        isCreator = true;
                        frontendAnalytics = FrontendAnalytics.From(privateAnalytics.Analytics);
                    }
                }
            }
        }

        return Ok(FrontendPollResults.FromSnapshot(
            snapshot, snapshot.FrontendQuestion ?? string.Empty, isCreator, textResponses, frontendAnalytics));
    }

    private static bool TryMapQuestionType(string? value, out string backendValue)
    {
        backendValue = value switch
        {
            "MultipleChoice" => "singleChoice",
            "YesNo" => "yesNo",
            "Rating" => "rating",
            "OpenText" => "openText",
            // Retain the pre-existing compatibility values for API clients already using Phase 9.
            "singleChoice" => "singleChoice",
            "yesNo" => "yesNo",
            "rating" => "rating",
            "openText" => "openText",
            _ => string.Empty
        };
        return backendValue.Length > 0;
    }

    private static string ToFrontendQuestionType(string value) => value switch
    {
        "singleChoice" => "MultipleChoice",
        "yesNo" => "YesNo",
        "rating" => "Rating",
        "openText" => "OpenText",
        _ => value
    };

    private static byte[]? HashVoterToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 256 || token.Any(char.IsControl))
        {
            return null;
        }

        return SHA256.HashData(Encoding.UTF8.GetBytes($"PollSurvey.PollPulse.Voter:{token}"));
    }

    private ObjectResult PollNotFound() =>
        Error(StatusCodes.Status404NotFound, "Không tìm thấy bình chọn.");

    private ObjectResult InvalidVote() =>
        Error(StatusCodes.Status400BadRequest, "Lựa chọn hoặc câu trả lời không hợp lệ.");

    private ObjectResult PollClosed() =>
        Error(StatusCodes.Status410Gone, "Bình chọn đã đóng.");

    private ObjectResult Error(int status, string message) =>
        StatusCode(status, new FrontendPollError(message));
}
