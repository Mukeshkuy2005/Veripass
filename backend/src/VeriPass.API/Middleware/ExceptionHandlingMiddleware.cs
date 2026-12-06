using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VeriPass.Application.Common.Exceptions;

namespace VeriPass.API.Middleware;

public partial class ExceptionHandlingMiddleware
{
    private const string GenericServerErrorMessage = "An unexpected error occurred. Please try again later.";
    private readonly RequestDelegate _next;
    private readonly ILogger<ExceptionHandlingMiddleware> _logger;
    private readonly IHostEnvironment _env;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public ExceptionHandlingMiddleware(
        RequestDelegate next,
        ILogger<ExceptionHandlingMiddleware> logger,
        IHostEnvironment env)
    {
        _next = next;
        _logger = logger;
        _env = env;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (Exception ex)
        {
            var correlationId = context.Response.Headers["X-Correlation-ID"].ToString();
            _logger.LogError(
                ex,
                "An unhandled exception occurred during {Method} {Path} (CorrelationId: {CorrelationId}).",
                context.Request.Method,
                context.Request.Path.Value,
                string.IsNullOrEmpty(correlationId) ? "none" : correlationId);

            if (context.Response.HasStarted)
            {
                _logger.LogWarning("The response has already started; skipping exception payload serialization.");
                throw;
            }

            await HandleExceptionAsync(context, ex);
        }
    }

    private async Task HandleExceptionAsync(HttpContext context, Exception exception)
    {
        context.Response.ContentType = "application/json";

        var detail = _env.IsDevelopment()
            ? SanitizeDetail(exception.Message, GenericServerErrorMessage)
            : GenericServerErrorMessage;

        object response = new
        {
            type = "https://tools.ietf.org/html/rfc7231#section-6.6.1",
            title = "An error occurred while processing your request.",
            status = (int)HttpStatusCode.InternalServerError,
            detail,
            errors = (object?)null
        };

        switch (exception)
        {
            case ValidationException valEx:
                context.Response.StatusCode = (int)HttpStatusCode.BadRequest;
                response = new
                {
                    type = "https://tools.ietf.org/html/rfc7231#section-6.5.1",
                    title = "Validation error.",
                    status = (int)HttpStatusCode.BadRequest,
                    detail = SanitizeDetail(valEx.Message, "One or more validation errors occurred."),
                    errors = (object?)valEx.Errors
                };
                break;

            case NotFoundException notFoundEx:
                context.Response.StatusCode = (int)HttpStatusCode.NotFound;
                response = new
                {
                    type = "https://tools.ietf.org/html/rfc7231#section-6.5.4",
                    title = "Resource not found.",
                    status = (int)HttpStatusCode.NotFound,
                    detail = SanitizeDetail(notFoundEx.Message, "The requested resource was not found."),
                    errors = (object?)null
                };
                break;

            case ForbiddenAccessException forbiddenEx:
                context.Response.StatusCode = (int)HttpStatusCode.Forbidden;
                response = new
                {
                    type = "https://tools.ietf.org/html/rfc7231#section-6.5.3",
                    title = "Access forbidden.",
                    status = (int)HttpStatusCode.Forbidden,
                    detail = SanitizeDetail(forbiddenEx.Message, "You do not have permission to perform this action."),
                    errors = (object?)null
                };
                break;

            default:
                context.Response.StatusCode = (int)HttpStatusCode.InternalServerError;
                break;
        }

        var json = JsonSerializer.Serialize(response, JsonOptions);
        await context.Response.WriteAsync(json);
    }

    private static string SanitizeDetail(string? message, string fallback)
    {
        if (string.IsNullOrWhiteSpace(message))
            return fallback;

        if (UnsafeTechnicalDetailPattern().IsMatch(message))
            return fallback;

        return message;
    }

    [GeneratedRegex(
        @"(https?://|/api/v?\d*/|SQLSTATE|Npgsql|EntityFrameworkCore|System\.[A-Z]|Microsoft\.[A-Z]|\.cs:line\s+\d+|\bat\s+[\w.$<>]+\s*\(|[A-Za-z]:\\)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UnsafeTechnicalDetailPattern();
}
