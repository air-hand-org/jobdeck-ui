using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using ui.Bff.Telemetry;

namespace ui.Bff.Endpoints;

public static class BrowserRumEndpoints
{
    public const int MaxBodyBytes = 8192;

    public static void AddBrowserRum(this IServiceCollection services)
    {
        services.AddMetrics();
        services.AddSingleton<BrowserRumMetrics>();
        services.AddControllers()
            .AddApplicationPart(typeof(BrowserRumController).Assembly)
            .ConfigureApiBehaviorOptions(options =>
            {
                options.InvalidModelStateResponseFactory = _ => new BadRequestResult();
                options.SuppressMapClientErrors = true;
            })
            .AddJsonOptions(options =>
            {
                options.JsonSerializerOptions.NumberHandling = JsonNumberHandling.Strict;
                options.JsonSerializerOptions.PropertyNameCaseInsensitive = false;
            });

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
        app.MapControllers();
    }

    public static void UseBrowserRumValidation(this WebApplication app)
    {
        app.Use(async (context, next) =>
        {
            if (!IsRum(context))
            {
                await next(context);
                return;
            }

            var request = context.Request;
            if (!request.HasJsonContentType())
            {
                context.Response.StatusCode = StatusCodes.Status415UnsupportedMediaType;
                return;
            }
            if (!IsSameOrigin(context))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
            var token = request.Headers["X-CSRF-TOKEN"];
            var antiforgery = context.RequestServices.GetRequiredService<IAntiforgery>();
            if (token.Count != 1 || string.IsNullOrEmpty(token[0]) || !await antiforgery.IsRequestValidAsync(context))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            // Also enforce the limit for unknown lengths and hosts with no request-size feature.
            var body = request.Body;
            var buffer = new byte[MaxBodyBytes + 1];
            int bytesRead;
            try
            {
                bytesRead = await body.ReadAtLeastAsync(buffer, buffer.Length, false, context.RequestAborted);
            }
            catch (BadHttpRequestException error) when (error.StatusCode == StatusCodes.Status413PayloadTooLarge)
            {
                context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
                return;
            }
            if (bytesRead > MaxBodyBytes)
            {
                context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
                return;
            }

            using var bufferedBody = new MemoryStream(buffer, 0, bytesRead, writable: false);
            request.Body = bufferedBody;
            try
            {
                await next(context);
            }
            finally
            {
                request.Body = body;
            }
        });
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

    private static bool IsRum(HttpContext context) =>
        context.GetEndpoint()?.Metadata.GetMetadata<ControllerActionDescriptor>()?.ControllerTypeInfo.AsType() == typeof(BrowserRumController);

    private static FixedWindowRateLimiterOptions Window(int limit) => new()
    {
        PermitLimit = limit,
        Window = TimeSpan.FromMinutes(1),
        QueueLimit = 0,
    };
}
