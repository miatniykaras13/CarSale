using Grpc.Core;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace BuildingBlocks.Exceptions.Handlers;

public class CustomExceptionHandler(ILogger<CustomExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext context,
        Exception exception,
        CancellationToken cancellationToken)
    {
        logger.LogError(
            "[ERROR] Unexpected error occured: {ExceptionMessage}. At the time {Time}",
            exception.Message,
            DateTime.UtcNow);

        (string Details, string Title, int StatusCode) details = exception switch
        {
            RpcException rpcException => (
                rpcException.Status.Detail,
                rpcException.GetType().Name,
                GetHttpStatusCode(rpcException.StatusCode)
            ),
            BadHttpRequestException badRequestException => (
                badRequestException.Message,
                badRequestException.GetType().Name,
                badRequestException.StatusCode
            ),
            _ => (
                exception.Message,
                exception.GetType().Name,
                StatusCodes.Status500InternalServerError
            )
        };

        context.Response.StatusCode = details.StatusCode;

        var problemDetails = new ProblemDetails()
        {
            Title = details.Title,
            Detail = details.Details,
            Status = details.StatusCode,
            Instance = context.Request.Path,
        };

        problemDetails.Extensions.Add("traceId", context.TraceIdentifier);

        context.Response.ContentType = "application/problem+json";
        await context.Response.WriteAsJsonAsync(problemDetails, cancellationToken);
        return true;
    }

    private static int GetHttpStatusCode(StatusCode rpcStatusCode) => rpcStatusCode switch
    {
        StatusCode.Cancelled => StatusCodes.Status499ClientClosedRequest,
        StatusCode.InvalidArgument => StatusCodes.Status400BadRequest,
        StatusCode.NotFound => StatusCodes.Status404NotFound,
        StatusCode.AlreadyExists => StatusCodes.Status409Conflict,
        StatusCode.PermissionDenied => StatusCodes.Status403Forbidden,
        StatusCode.Unauthenticated => StatusCodes.Status401Unauthorized,
        _ => StatusCodes.Status500InternalServerError
    };
}
