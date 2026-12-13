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
            RequestProblem known => (Status: known.Status, Title: known.Title, Detail: known.Message, Code: known.Code),
            BadHttpRequestException invalid => (Status: invalid.StatusCode, Title: "Invalid HTTP request", Detail: "", Code: (string?)null),
            DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.ForeignKeyViolation } }
                => (Status: 409, Title: "Operation conflicts with current state", Detail: "", Code: (string?)null),
            _ => (Status: 500, Title: "The request could not be completed", Detail: "", Code: (string?)null)
        };
        if (problem.Status == 500) logger.LogError("Unhandled API error {Type}, trace {TraceId}.", exception.GetType().Name, http.TraceIdentifier);
        var extensions = problem.Code is null ? null : new Dictionary<string, object?> { ["code"] = problem.Code };
        await Results.Problem(statusCode: problem.Status, title: problem.Title,
            detail: problem.Detail.Length == 0 ? null : problem.Detail, extensions: extensions).ExecuteAsync(http);
        return true;
    }
}
