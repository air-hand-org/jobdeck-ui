using Grpc.Core;
using Jobdeck.Auth.V1;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Trace;
using ui.Bff.Client;
using ui.Bff.Telemetry;

namespace UI.Tests.Bff;

public sealed class AuthTracePropagationTests
{
    [Fact]
    public async Task GitHubExchangeSendsCurrentTraceToAuth()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var receiver = WebApplication.CreateBuilder();
        receiver.WebHost.ConfigureKestrel(options =>
            options.Listen(System.Net.IPAddress.Loopback, 0, endpoint => endpoint.Protocols = HttpProtocols.Http2));
        receiver.Services.AddGrpc();
        await using var app = receiver.Build();
        app.MapGrpcService<TraceReceiver>();
        await app.StartAsync(cancellationToken);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddOpenTelemetry().WithTracing(tracing => tracing
            .AddSource(UiTelemetry.ActivitySourceName)
            .AddGrpcClientInstrumentation());
        services.AddGrpcClient<AuthService.AuthServiceClient>(options => options.Address = new Uri(app.Urls.Single()));
        services.AddTransient<AuthApiClient>();
        await using var provider = services.BuildServiceProvider();
        _ = provider.GetRequiredService<TracerProvider>();
        using var root = UiTelemetry.Source.StartActivity("github-callback-test")!;

        var result = await provider.GetRequiredService<AuthApiClient>().ExchangeGitHubTokenAsync("test-token", cancellationToken);

        Assert.True(result.IsSuccess);
        var traceparent = Assert.IsType<string>(result.Value?.AccessToken).Split('-');
        Assert.Equal(4, traceparent.Length);
        Assert.Equal(root.TraceId.ToString(), traceparent[1]);
        Assert.NotEqual(root.SpanId.ToString(), traceparent[2]);
    }

    public sealed class TraceReceiver : AuthService.AuthServiceBase
    {
        public override Task<ExchangeExternalTokenResponse> ExchangeExternalToken(ExchangeExternalTokenRequest request, ServerCallContext context)
        {
            return Task.FromResult(new ExchangeExternalTokenResponse
            {
                Token = new Token { AccessToken = context.RequestHeaders.GetValue("traceparent") ?? "" },
            });
        }
    }
}