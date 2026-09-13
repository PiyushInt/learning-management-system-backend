using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Lms.Api.Infrastructure;

public sealed class ApiException(int status, string code, string message) : Exception(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
}

public static class ApiErrors
{
    public static object Body(HttpContext context, string message, string code) =>
        new { error = new { message, code, requestId = context.TraceIdentifier } };

    public static Task Write(HttpContext context, int status, string message, string code)
    {
        context.Response.StatusCode = status;
        return context.Response.WriteAsJsonAsync(Body(context, message, code));
    }

    public static async Task Middleware(HttpContext context, RequestDelegate next)
    {
        context.TraceIdentifier = Guid.NewGuid().ToString();
        var logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Lms.Request");
        // Never log request bodies, query strings, Authorization headers, or database parameters.
        logger.LogInformation("{Method} {Path} {RequestId}", context.Request.Method, context.Request.Path, context.TraceIdentifier);
        context.Response.Headers.XContentTypeOptions = "nosniff";
        context.Response.Headers["X-Frame-Options"] = "SAMEORIGIN";
        context.Response.Headers["Referrer-Policy"] = "no-referrer";
        try
        {
            if (context.Request.ContentLength > 10 * 1024)
                throw new ApiException(413, "PAYLOAD_TOO_LARGE", "Request body exceeds 10 KiB");
            await next(context);
        }
        catch (ApiException ex) { await Write(context, ex.Status, ex.Message, ex.Code); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        { await Write(context, 409, "Resource already exists", "CONFLICT"); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation })
        { await Write(context, 404, "Referenced resource not found", "NOT_FOUND"); }
        catch (BadHttpRequestException ex)
        { await Write(context, ex.StatusCode, "Invalid request", "VALIDATION_ERROR"); }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested) { }
        catch (Exception ex)
        {
            // Exception messages can contain user data from PostgreSQL; log the type only.
            logger.LogError("Unhandled {ExceptionType} for {RequestId}", ex.GetType().Name, context.TraceIdentifier);
            await Write(context, 500, "Internal Server Error", "INTERNAL_ERROR");
        }
    }
}
