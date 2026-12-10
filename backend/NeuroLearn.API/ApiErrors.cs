using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;
using NeuroLearn.Application;
using Npgsql;

namespace NeuroLearn.API;

public sealed class ApiErrors(ILogger<ApiErrors> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext http, Exception exception, CancellationToken cancellationToken)
    {
        var problem = exception switch
        {
            RequestProblem known => (known.Status, known.Title, known.Message),
            BadHttpRequestException invalid => (invalid.StatusCode, "Invalid HTTP request", ""),
            DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.ForeignKeyViolation } }
                => (409, "Operation conflicts with current state", ""),
            _ => (500, "The request could not be completed", "")
        };
        if (problem.Item1 == 500) logger.LogError("Unhandled API error {Type}, trace {TraceId}.", exception.GetType().Name, http.TraceIdentifier);
        await Results.Problem(statusCode: problem.Item1, title: problem.Item2,
            detail: problem.Item3.Length == 0 ? null : problem.Item3).ExecuteAsync(http);
        return true;
    }
}
