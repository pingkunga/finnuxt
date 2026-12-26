using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using PortfolioTracker.Application.Common.Exceptions;
using PortfolioTracker.Application.Features.Risk;

namespace PortfolioTracker.Api;

public class GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext ctx, Exception ex, CancellationToken ct)
    {
        var (status, title) = ex switch
        {
            NotFoundException => (404, "Not found"),
            ValidationException => (400, "Validation failed"),
            BadHttpRequestException => (400, "Bad request"),
            DuplicateNameException or EmailAlreadyRegisteredException => (409, "Conflict"),
            InvalidCredentialsException or InvalidRefreshTokenException => (401, "Unauthorized"),
            RegistrationClosedException => (403, "Forbidden"),
            EngineUnavailableException => (503, "Engine unavailable"),
            _ => (500, "Server error")
        };
        if (status == 500) logger.LogError(ex, "Unhandled exception");

        ctx.Response.StatusCode = status;
        await ctx.Response.WriteAsJsonAsync(new ProblemDetails
        {
            Status = status,
            Title = title,
            Detail = status == 500 ? "Something went wrong." : ex is BadHttpRequestException ? "Invalid request body." : ex.Message
        }, ct);
        return true;
    }
}
