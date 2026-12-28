using HomeDeskGo.Backend.Web.Middleware;
using HomeDeskGo.Contracts.Common.Models;
using HomeDeskGo.UI.Web.Client.Infrastructure.Auth;
using HomeDeskGo.UI.Web.Infrastructure.Auth;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace HomeDeskGo.Tests.Auth;

public sealed class AuthCancellationTests
{
    [Fact]
    public async Task CallerCancellationIsPreservedAndDependencyTimeoutGetsAnEnvelopeAsync()
    {
        using var caller = new CancellationTokenSource();
        caller.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AuthApiErrors.CallAsync<bool>(
            () => Task.FromCanceled<Response<bool>>(caller.Token), caller.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ServerAuthApiErrors.CallAsync(
            () => Task.FromCanceled<Response>(caller.Token), caller.Token));
        Response<bool> timeout = await AuthApiErrors.CallAsync<bool>(() =>
            Task.FromException<Response<bool>>(new OperationCanceledException("Dependency timeout")));
        Assert.Equal(503, timeout.StatusCode);
    }

    [Fact]
    public async Task AbortedApiRequestDoesNotWriteAnErrorResponseAsync()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var context = new DefaultHttpContext { RequestAborted = cancellation.Token };
        context.Request.Path = "/api/two-factor/login";
        context.Response.Body = new MemoryStream();
        var middleware = new ExceptionMiddleware(NullLogger<ExceptionMiddleware>.Instance);
        await middleware.InvokeAsync(context, _ => Task.FromCanceled(cancellation.Token));
        Assert.Equal(0, context.Response.Body.Length);
        Assert.False(context.Response.HasStarted);
    }

    [Theory]
    [InlineData("Development", "/_blazor")]
    [InlineData("Production", "/_blazor")]
    [InlineData("Development", "/api/tokens/current")]
    public async Task DatabaseTimeoutDoesNotExposeRequestOrDependencyDetails(string environment, string path)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(
            new WebApplicationOptions { EnvironmentName = environment });
        builder.Logging.ClearProviders();
        builder.Services.AddScoped<ExceptionMiddleware>();
        await using WebApplication app = builder.Build();
        app.Urls.Add("http://127.0.0.1:0");
        if (app.Environment.IsDevelopment()) app.UseDeveloperExceptionPage();
        app.UseMiddleware<ExceptionMiddleware>();
        app.Run(_ => throw new NpgsqlException("fixture-database-detail", new TimeoutException()));
        await app.StartAsync();

        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        client.DefaultRequestHeaders.Add("Cookie", "fixture=private-test-marker");
        using var response = await client.GetAsync(path);
        Assert.Equal(System.Net.HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        string body = await response.Content.ReadAsStringAsync();
        Assert.Contains("temporarily unavailable", body);
        Assert.DoesNotContain("private-test-marker", body);
        Assert.DoesNotContain("fixture-database-detail", body);
    }
}
