using EventTicketing.Api.Services;
using EventTicketing.Shared;
using Microsoft.AspNetCore.Mvc;

namespace EventTicketing.Api.Controllers;

[ApiController]
[Produces("application/json")]
public abstract class ApiControllerBase : ControllerBase
{
    /// <summary>Identity user id from the JWT "sub" claim.</summary>
    protected string MemberId => User.FindFirst("sub")?.Value ?? "";

    protected string MemberEmail => User.FindFirst("email")?.Value ?? "";

    /// <summary>Turns a failed ServiceResult into 400/403/404/409 with an ApiError body.</summary>
    protected ActionResult Failure<T>(ServiceResult<T> result) => result.Kind switch
    {
        FailureKind.NotFound => NotFound(result.Error),
        FailureKind.Conflict => Conflict(result.Error),
        FailureKind.Forbidden => StatusCode(StatusCodes.Status403Forbidden, result.Error),
        _ => BadRequest(result.Error)
    };

    protected NotFoundObjectResult EventNotFound() =>
        NotFound(new ApiError(ApiErrorCodes.NotFound, "That event no longer exists."));
}
