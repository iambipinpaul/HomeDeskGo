using System.Net;
using System.Text.Json;
using HomeDeskGo.Backend.Errors;
using HomeDeskGo.Contracts.Common.Models;
using HomeDeskGo.Contracts.Common;
using FluentValidation.Results;
using Npgsql;

namespace HomeDeskGo.Backend.Web.Middleware;

public class ExceptionMiddleware(ILogger<ExceptionMiddleware> logger) : IMiddleware
{
    public async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        try
        {
            await next(context);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // The caller disconnected. Do not log an application failure or write a response.
        }
        catch (Exception exception) when (IsDependencyUnavailable(exception))
        {
            // JWT validation can touch PostgreSQL even on a Blazor transport request.
            // Never pass a dependency outage to the developer page with request cookies.
            logger.LogWarning("Dependency unavailable for request {RequestId}", context.TraceIdentifier);
            if (context.Response.HasStarted)
            {
                context.Abort();
                return;
            }

            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            context.Response.Headers.CacheControl = "no-store";
            await context.Response.WriteAsJsonAsync(new { message = "Service temporarily unavailable." },
                context.RequestAborted);
        }
        catch (Exception exception)
        {
            // For non-API requests (Blazor pages, static files), re-throw so the standard
            // ASP.NET Core error handling (UseExceptionHandler("/Error")) shows a proper error page
            // instead of raw JSON.
            if (!context.Request.Path.StartsWithSegments($"/{ApiRoutes.ApiPrefix}"))
            {
                throw;
            }

            logger.LogError(exception, exception.Message);
            var res = new Response { IsError = true };
            var errorResult = new ErrorResult { };
            if (exception is not AppException && exception.InnerException != null)
            {
                while (exception.InnerException != null)
                {
                    exception = exception.InnerException;
                }
            }

            if (exception is FluentValidation.ValidationException fluentException)
            {
                errorResult.Message = "One or More Validations failed.";
                foreach (ValidationFailure? error in fluentException.Errors)
                {
                    errorResult.Messages.Add(error.ErrorMessage);
                }
            }

            switch (exception)
            {
                case AppException e:
                    res.StatusCode = (int)e.StatusCode;
                    if (e.ErrorMessages is not null)
                    {
                        errorResult.Messages = e.ErrorMessages;
                    }

                    errorResult.Message = e.Message;
                    break;

                case NpgsqlException:
                    res.StatusCode = (int)HttpStatusCode.InternalServerError;
                    errorResult.Message = "A database error occurred.";
                    break;

                case KeyNotFoundException:
                    res.StatusCode = (int)HttpStatusCode.NotFound;
                    break;

                case FluentValidation.ValidationException:
                    res.StatusCode = (int)HttpStatusCode.BadRequest;
                    break;

                default:
                    res.StatusCode = (int)HttpStatusCode.InternalServerError;
                    break;
            }

            res.Error = errorResult;
            HttpResponse response = context.Response;
            if (!response.HasStarted)
            {
                response.ContentType = "application/json";
                response.StatusCode = res.StatusCode;
                await response.WriteAsync(JsonSerializer.Serialize(res));
            }
            else
            {
                // Log.Warning("Can't write error response. Response has already started.");
            }
        }
    }

    private static bool IsDependencyUnavailable(Exception exception)
    {
        for (Exception? cause = exception; cause is not null; cause = cause.InnerException)
        {
            if (cause is NpgsqlException { IsTransient: true } or TimeoutException)
                return true;
        }
        return false;
    }
}
