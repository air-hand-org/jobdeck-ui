using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http.Features;
using ui.Bff.Telemetry;
using ui.Client.Telemetry;

namespace ui.Bff.Endpoints;

public static class BrowserRumEndpoints
{
    public const int MaxBodyBytes = 8192;
    private const string JsonPath = "/rum/v1/metrics";

    public static void AddBrowserRum(this IServiceCollection services)
    {
        services.AddMetrics();
        services.AddSingleton<BrowserRumMetrics>();

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            var endpoint = PartitionedRateLimiter.Create<HttpContext, string>(context => IsRum(context)
                ? RateLimitPartition.GetFixedWindowLimiter("rum", _ => Window(600))
                : RateLimitPartition.GetNoLimiter("other"));
            var client = PartitionedRateLimiter.Create<HttpContext, string>(context => IsRum(context)
                ? RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => Window(60))
                : RateLimitPartition.GetNoLimiter("other"));
            options.GlobalLimiter = PartitionedRateLimiter.CreateChained(endpoint, client);
        });
    }

    public static void UseBrowserRumLimits(this WebApplication app)
    {
        app.Use(async (context, next) =>
        {
            if (IsRum(context))
            {
                if (context.Features.Get<IStatusCodePagesFeature>() is { } errors)
                {
                    errors.Enabled = false;
                }
                if (context.Request.ContentLength > MaxBodyBytes)
                {
                    context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
                    return;
                }
                if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
                {
                    limit.MaxRequestBodySize = MaxBodyBytes;
                }
            }
            await next(context);
        });
        app.UseRateLimiter();
    }

    public static void MapBrowserRum(this WebApplication app)
    {
        app.MapPost(JsonPath, ReportJsonAsync).WithMetadata(new RumEndpoint()).AllowAnonymous();
    }

    private static bool IsSameOrigin(HttpContext context)
    {
        var request = context.Request;
        var fetchSite = request.Headers["Sec-Fetch-Site"];
        if ((fetchSite.Count != 0 && fetchSite != "same-origin") ||
            request.Headers.Origin.Count != 1 ||
            !Uri.TryCreate(request.Headers.Origin.ToString(), UriKind.Absolute, out var origin) ||
            origin.Scheme is not ("https" or "http") || origin.PathAndQuery != "/" ||
            origin.UserInfo.Length != 0 || origin.Fragment.Length != 0 ||
            !string.Equals(origin.Authority, request.Host.Value, StringComparison.OrdinalIgnoreCase) ||
            // TLS may terminate at the ingress. Never use untrusted forwarding headers.
            (origin.Scheme != request.Scheme && !(origin.Scheme == "https" && fetchSite == "same-origin")))
        {
            return false;
        }
        return true;
    }

    private static bool IsRum(HttpContext context) => context.GetEndpoint()?.Metadata.GetMetadata<RumEndpoint>() is not null;

    private static FixedWindowRateLimiterOptions Window(int limit) => new()
    {
        PermitLimit = limit,
        Window = TimeSpan.FromMinutes(1),
        QueueLimit = 0,
    };

    private static async Task<IResult> ReportJsonAsync(HttpContext context, IAntiforgery antiforgery, BrowserRumMetrics metrics)
    {
        if (!context.Request.HasJsonContentType())
        {
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        }
        if (!IsSameOrigin(context))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }
        if (context.Request.Headers["X-CSRF-TOKEN"].Count != 1 || string.IsNullOrEmpty(context.Request.Headers["X-CSRF-TOKEN"]) ||
            !await antiforgery.IsRequestValidAsync(context))
        {
            return Results.BadRequest();
        }

        try
        {
            var buffer = new byte[MaxBodyBytes + 1];
            var bytesRead = await context.Request.Body.ReadAtLeastAsync(buffer, buffer.Length, false, context.RequestAborted);
            if (bytesRead > MaxBodyBytes)
            {
                return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            }
            var report = JsonSerializer.Deserialize(buffer.AsSpan(0, bytesRead), BrowserRumJsonContext.Default.BrowserRumReport);
            return report is not null && metrics.TryRecord(report, context.User.Identity?.IsAuthenticated == true)
                ? Results.NoContent()
                : Results.BadRequest();
        }
        catch (JsonException)
        {
            return Results.BadRequest();
        }
        catch (BadHttpRequestException error) when (error.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        }
    }

    private sealed class RumEndpoint;
}
