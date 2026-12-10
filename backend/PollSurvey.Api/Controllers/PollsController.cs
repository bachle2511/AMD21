using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using PollSurvey.Api.Contracts.Polls;
using PollSurvey.Api.Security;
using PollSurvey.Api.Services;

namespace PollSurvey.Api.Controllers;

[ApiController]
[Route("polls")]
public sealed class PollsController(
    PollService polls,
    PollVotingService voting,
    PollAnalyticsService analytics,
    PollVoterCookie voterCookie,
    TimeProvider timeProvider) : ControllerBase
{
    [HttpPost]
    [PollMutationGuard]
    [ProducesResponseType<PollResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<PollResponse>> Create(CreatePollRequest request, CancellationToken cancellationToken)
    {
        var utcNow = timeProvider.GetUtcNow().UtcDateTime;
        var errors = PollValidator.Validate(request, utcNow);
        if (errors.Count > 0)
        {
            return ValidationProblem(new ValidationProblemDetails(errors));
        }

        var (poll, credential) = await polls.CreateAsync(request, utcNow, cancellationToken);
        var location = Url.Action(nameof(GetByCode), new { code = poll.Code })!;
        Response.Headers.CacheControl = "no-store";
        Response.Cookies.Append(PollCreatorCredential.CookieName, credential, new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Lax,
            MaxAge = TimeSpan.FromDays(30),
            Path = location
        });

        return Created(location, poll);
    }

    [HttpGet("{code}")]
    [ProducesResponseType<PollResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PollResponse>> GetByCode(string code, CancellationToken cancellationToken)
    {
        var poll = await polls.GetByCodeAsync(code, cancellationToken);
        if (poll is null)
        {
            return PollNotFound();
        }

        Response.Headers.CacheControl = "no-store";
        voterCookie.EnsureIssued(HttpContext);
        return Ok(poll);
    }

    [HttpPost("{code}/vote")]
    [PollMutationGuard]
    [ProducesResponseType<VoteResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<VoteResponse>> Vote(string code, SubmitVoteRequest request, CancellationToken cancellationToken)
    {
        if (!PollVotingService.IsValidOptionNumber(request.OptionNumber))
        {
            return InvalidOption();
        }

        var result = await voting.VoteAsync(code, (byte)request.OptionNumber, voterCookie.GetVoterHash(Request), cancellationToken);
        return result.Outcome switch
        {
            VoteOutcome.Accepted when result.Vote is not null => Ok(result.Vote),
            VoteOutcome.InvalidOption => InvalidOption(),
            VoteOutcome.InvalidVoter => InvalidVoter(),
            VoteOutcome.NotFound => PollNotFound(),
            VoteOutcome.Duplicate => PollProblem(StatusCodes.Status409Conflict, "This session has already voted.", "duplicate_vote"),
            VoteOutcome.Closed => PollClosed(),
            VoteOutcome.IncompatibleQuestionType => PollProblem(StatusCodes.Status409Conflict, "This poll type does not accept votes here.", "question_type_mismatch"),
            _ => throw new InvalidOperationException("Unexpected vote outcome.")
        };
    }

    [HttpGet("{code}/results")]
    [ProducesResponseType<PollResultsResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PollResultsResponse>> GetResults(string code, CancellationToken cancellationToken)
    {
        var results = await voting.GetResultsAsync(code, cancellationToken);
        Response.Headers.CacheControl = "no-store";
        return results is null ? PollNotFound() : Ok(results);
    }

    [HttpGet("{code}/analytics")]
    [ProducesResponseType<PollAnalyticsResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<PollAnalyticsResponse>> GetAnalytics(
        string code, [FromQuery] string? from, [FromQuery] string? to, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        if (!Request.IsHttps)
        {
            return PollProblem(StatusCodes.Status403Forbidden, "HTTPS is required to read poll analytics.", "https_required");
        }

        if ((Request.Query.TryGetValue(nameof(from), out var fromValues) && (fromValues.Count != 1 || from is null)) ||
            (Request.Query.TryGetValue(nameof(to), out var toValues) && (toValues.Count != 1 || to is null)) ||
            !AnalyticsTimeRange.TryCreate(from, to, timeProvider.GetUtcNow(), out var range))
        {
            return PollProblem(StatusCodes.Status400BadRequest,
                "Use ISO 8601 timestamps with an explicit UTC offset and a non-empty range of at most seven days.",
                "invalid_time_range");
        }

        var result = await analytics.GetAnalyticsAsync(
            code, Request.Cookies[PollCreatorCredential.CookieName], range, cancellationToken);
        return result.Outcome switch
        {
            AnalyticsOutcome.Found when result.Analytics is not null => Ok(result.Analytics),
            AnalyticsOutcome.MissingCredential => MissingCreatorCredential(),
            AnalyticsOutcome.InvalidCredential => InvalidCreatorCredential(),
            AnalyticsOutcome.NotFound => PollNotFound(),
            AnalyticsOutcome.IncompatibleQuestionType => PollProblem(StatusCodes.Status409Conflict,
                "Analytics are available for polls with vote options.", "question_type_mismatch"),
            _ => throw new InvalidOperationException("Unexpected poll analytics outcome.")
        };
    }

    [HttpPut("{code}/closure")]
    [PollMutationGuard]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Close(string code, CancellationToken cancellationToken)
    {
        var outcome = await voting.CloseAsync(code, Request.Cookies[PollCreatorCredential.CookieName], cancellationToken);
        return outcome switch
        {
            CloseOutcome.Closed => NoContent(),
            CloseOutcome.MissingCredential => MissingCreatorCredential(),
            CloseOutcome.InvalidCredential => InvalidCreatorCredential(),
            CloseOutcome.NotFound => PollNotFound(),
            _ => throw new InvalidOperationException("Unexpected poll closure outcome.")
        };
    }

    [HttpPost("{code}/responses")]
    [PollMutationGuard]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> SubmitOpenTextResponse(
        string code, SubmitOpenTextResponseRequest request, CancellationToken cancellationToken)
    {
        var outcome = await voting.SubmitOpenTextResponseAsync(code, request.Answer, voterCookie.GetVoterHash(Request), cancellationToken);
        return outcome switch
        {
            OpenTextSubmitOutcome.Accepted => NoContent(),
            OpenTextSubmitOutcome.InvalidAnswer => PollProblem(StatusCodes.Status400BadRequest, "Enter an answer with 1 to 1000 characters.", "invalid_answer"),
            OpenTextSubmitOutcome.InvalidVoter => InvalidVoter(),
            OpenTextSubmitOutcome.NotFound => PollNotFound(),
            OpenTextSubmitOutcome.Duplicate => PollProblem(StatusCodes.Status409Conflict, "This session has already answered.", "duplicate_response"),
            OpenTextSubmitOutcome.Closed => PollClosed(),
            OpenTextSubmitOutcome.IncompatibleQuestionType => OpenTextTypeMismatch(),
            _ => throw new InvalidOperationException("Unexpected text response outcome.")
        };
    }

    [HttpGet("{code}/responses")]
    [ProducesResponseType<OpenTextResponsesPage>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<OpenTextResponsesPage>> GetOpenTextResponses(
        string code, [FromQuery] string? limit, [FromQuery] string? after, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        if (!Request.IsHttps)
        {
            return PollProblem(StatusCodes.Status403Forbidden, "HTTPS is required to read text responses.", "https_required");
        }

        var pageSize = 20;
        if (Request.Query.TryGetValue(nameof(limit), out var limits) &&
            (limits.Count != 1 || !int.TryParse(limit, NumberStyles.None, CultureInfo.InvariantCulture, out pageSize)))
        {
            return InvalidPagination();
        }

        long? cursor = null;
        if (Request.Query.TryGetValue(nameof(after), out var cursors))
        {
            if (cursors.Count != 1 || !long.TryParse(after, NumberStyles.None, CultureInfo.InvariantCulture, out var afterId))
            {
                return InvalidPagination();
            }

            cursor = afterId;
        }

        var result = await voting.GetOpenTextResponsesAsync(
            code, Request.Cookies[PollCreatorCredential.CookieName], pageSize, cursor, cancellationToken);
        return result.Outcome switch
        {
            OpenTextReadOutcome.Found when result.Page is not null => Ok(result.Page),
            OpenTextReadOutcome.InvalidPagination => InvalidPagination(),
            OpenTextReadOutcome.MissingCredential => MissingCreatorCredential(),
            OpenTextReadOutcome.InvalidCredential => InvalidCreatorCredential(),
            OpenTextReadOutcome.NotFound => PollNotFound(),
            OpenTextReadOutcome.IncompatibleQuestionType => OpenTextTypeMismatch(),
            _ => throw new InvalidOperationException("Unexpected reading of text responses.")
        };
    }

    private ObjectResult PollNotFound() =>
        PollProblem(StatusCodes.Status404NotFound, "Poll was not found.", "poll_not_found");

    private ObjectResult InvalidOption() =>
        PollProblem(StatusCodes.Status400BadRequest, "Choose a valid option from this poll.", "invalid_option");

    private ObjectResult InvalidVoter() =>
        PollProblem(StatusCodes.Status400BadRequest, "A valid voter session is required.", "invalid_voter");

    private ObjectResult PollClosed() =>
        PollProblem(StatusCodes.Status409Conflict, "The poll is closed.", "poll_closed");

    private ObjectResult MissingCreatorCredential() =>
        PollProblem(StatusCodes.Status401Unauthorized, "A creator credential is required.", "creator_credential_required");

    private ObjectResult InvalidCreatorCredential() =>
        PollProblem(StatusCodes.Status403Forbidden, "The creator credential is not valid for this poll.", "invalid_creator_credential");

    private ObjectResult OpenTextTypeMismatch() =>
        PollProblem(StatusCodes.Status409Conflict, "This poll does not accept text responses.", "question_type_mismatch");

    private ObjectResult InvalidPagination() =>
        PollProblem(StatusCodes.Status400BadRequest, "Use a limit from 1 to 100 and a positive cursor when provided.", "invalid_pagination");

    private ObjectResult PollProblem(int status, string title, string code) =>
        Problem(statusCode: status, title: title, extensions: new Dictionary<string, object?> { ["code"] = code });
}
