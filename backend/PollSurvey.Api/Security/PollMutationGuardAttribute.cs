using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace PollSurvey.Api.Security;

[AttributeUsage(AttributeTargets.Method)]
internal sealed class PollMutationGuardAttribute : Attribute, IAuthorizationFilter
{
    public void OnAuthorization(AuthorizationFilterContext context)
    {
        var request = context.HttpContext.Request;
        if (!request.IsHttps)
        {
            context.Result = Forbidden("HTTPS is required to change a poll.", "https_required");
        }
        else if (!PollRequestOrigin.IsAllowed(request))
        {
            context.Result = Forbidden("The request origin is not allowed.", "invalid_origin");
        }
    }

    private static ObjectResult Forbidden(string title, string code)
    {
        var problem = new ProblemDetails
        {
            Status = StatusCodes.Status403Forbidden,
            Title = title,
            Extensions = { ["code"] = code }
        };

        return new ObjectResult(problem)
        {
            StatusCode = problem.Status,
            ContentTypes = { "application/problem+json" }
        };
    }
}
