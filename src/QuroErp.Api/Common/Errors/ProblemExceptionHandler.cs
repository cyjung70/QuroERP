using Microsoft.AspNetCore.Diagnostics;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Contracts.Common;
using QuroErp.Domain.Common;

namespace QuroErp.Api.Common.Errors;

/// <summary>
/// Maps known exceptions to ProblemDetails with code and args (api.md "오류", quro-api step 5):
/// BadRequestException → 400, RowErrorsException and FieldErrorsException → 400 with "errors", ForbiddenException → 403,
/// DomainException → 422 (ConfirmationRequiredException adds confirmField), NotFoundException → 404, ConflictException and ConcurrencyException → 409, AuthException → AUTH-xxx status with localized title and detail. Other exceptions fall through to the default handler (500).
/// </summary>
public sealed class ProblemExceptionHandler(IProblemDetailsService problemDetails) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is AuthException auth)
        {
            return await AuthProblems.WriteAsync(httpContext, auth);
        }

        var (status, code, args) = exception switch
        {
            BadRequestException e => (StatusCodes.Status400BadRequest, e.Code, e.Args),
            RowErrorsException e => (StatusCodes.Status400BadRequest, e.Code, e.Args),
            FieldErrorsException e => (StatusCodes.Status400BadRequest, e.Code, e.Args),
            ForbiddenException e => (StatusCodes.Status403Forbidden, e.Code, e.Args),
            DomainException e => (StatusCodes.Status422UnprocessableEntity, e.Code, e.Args),
            NotFoundException e => (StatusCodes.Status404NotFound, e.Code, e.Args),
            ConflictException e => (StatusCodes.Status409Conflict, e.Code, e.Args),
            ConcurrencyException => (StatusCodes.Status409Conflict, ConcurrencyException.Code, (IReadOnlyList<object>)[]),
            _ => (0, null, null),
        };
        if (code is null)
        {
            return false;
        }

        httpContext.Response.StatusCode = status;
        var context = new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = exception,
            ProblemDetails =
            {
                Status = status,
                Extensions = { ["code"] = code, ["args"] = args },
            },
        };
        if (exception is ConfirmationRequiredException confirmation)
        {
            context.ProblemDetails.Extensions["confirmField"] = confirmation.ConfirmField;
        }
        if (exception is RowErrorsException rows)
        {
            context.ProblemDetails.Extensions["errors"] = rows.Errors;
        }
        if (exception is FieldErrorsException fields)
        {
            // BC-BR-683: every cell error at once, row 0 the header
            context.ProblemDetails.Extensions["errors"] =
                fields.Errors.Select(e => new FieldErrorDto(e.Row, e.Field, e.Value, e.Code, e.Args)).ToList();
        }
        return await problemDetails.TryWriteAsync(context);
    }
}
