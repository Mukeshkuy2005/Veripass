using System.Text.Json;
using FluentAssertions;
using FluentValidation.Results;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using VeriPass.API.Middleware;
using VeriPass.Application.Common.Exceptions;

namespace VeriPass.API.FunctionalTests;

public class ExceptionHandlingMiddlewareTests
{
    private sealed class TestHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Production;
        public string ApplicationName { get; set; } = "VeriPass.API";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static async Task<(int StatusCode, JsonDocument Body)> InvokeMiddlewareAsync(
        Exception exceptionToThrow,
        string environmentName)
    {
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();
        context.Request.Method = HttpMethods.Get;
        context.Request.Path = "/api/v1/suppliers";

        var env = new TestHostEnvironment { EnvironmentName = environmentName };
        var middleware = new ExceptionHandlingMiddleware(
            _ => throw exceptionToThrow,
            NullLogger<ExceptionHandlingMiddleware>.Instance,
            env);

        await middleware.InvokeAsync(context);

        context.Response.Body.Seek(0, SeekOrigin.Begin);
        using var reader = new StreamReader(context.Response.Body);
        var json = await reader.ReadToEndAsync();
        return (context.Response.StatusCode, JsonDocument.Parse(json));
    }

    [Fact]
    public async Task Production_UnhandledException_DoesNotLeakExceptionMessageOrStackTrace()
    {
        var internalException = new InvalidOperationException(
            "Npgsql connection failed to Host=internal-db at C:\\Veripass\\src\\Repo.cs:line 42 calling /api/v1/suppliers");

        var (status, body) = await InvokeMiddlewareAsync(internalException, Environments.Production);

        status.Should().Be(StatusCodes.Status500InternalServerError);
        var detail = body.RootElement.GetProperty("detail").GetString();
        detail.Should().Be("An unexpected error occurred. Please try again later.");
        detail.Should().NotContain("Npgsql");
        detail.Should().NotContain("Host=internal-db");
        detail.Should().NotContain("/api/v1");
        detail.Should().NotContain(".cs:line");
    }

    [Fact]
    public async Task ValidationException_Returns400WithSanitizedDetailsAndFieldErrors()
    {
        var failures = new[]
        {
            new ValidationFailure("Email", "A valid email address is required.")
        };
        var valEx = new ValidationException(failures);

        var (status, body) = await InvokeMiddlewareAsync(valEx, Environments.Production);

        status.Should().Be(StatusCodes.Status400BadRequest);
        body.RootElement.GetProperty("title").GetString().Should().Be("Validation error.");
        body.RootElement.GetProperty("errors").GetProperty("Email")[0].GetString()
            .Should().Be("A valid email address is required.");
    }

    [Fact]
    public async Task NotFoundException_SanitizesAccidentalTechnicalPathsInMessage()
    {
        var notFoundEx = new NotFoundException("Failed looking up /api/v1/businesses/999 at C:\\Veripass\\Handler.cs:line 10");

        var (status, body) = await InvokeMiddlewareAsync(notFoundEx, Environments.Production);

        status.Should().Be(StatusCodes.Status404NotFound);
        var detail = body.RootElement.GetProperty("detail").GetString();
        detail.Should().Be("The requested resource was not found.");
        detail.Should().NotContain("/api/v1");
        detail.Should().NotContain(".cs:line");
    }
}
