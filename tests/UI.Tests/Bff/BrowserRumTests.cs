using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.RegularExpressions;
using Jobdeck.Auth.V1;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using ui.Bff.Auth;
using ui.Bff.Client;
using ui.Bff.Components;
using ui.Bff.Endpoints;
using ui.Bff.Session;
using JobIndex = ui.Client.Components.Pages.JobPages.Index;

namespace UI.Tests.Bff;

public sealed class BrowserRumTests
{
    [Theory]
    [InlineData("/", "home")]
    [InlineData("/account/login", "login")]
    [InlineData("/Error", "other")]
    public async Task AnonymousDocumentRecordsOnlyPresentMetrics(string path, string page)
    {
        await using var app = await CreateAppAsync();
        using var metrics = new MeterCapture();
        using var client = app.GetTestClient();
        using var document = await client.GetAsync(path, TestContext.Current.CancellationToken);
        document.EnsureSuccessStatusCode();
        var html = await document.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.DoesNotContain("\"type\":\"webassembly\"", html);
        var token = WebUtility.HtmlDecode(Regex.Match(html, "name=\"jobdeck-rum-csrf\" content=\"([^\"]+)\"").Groups[1].Value);
        Assert.NotEmpty(token);
        using var response = await PostAsync(client, $$"""{"page":"{{page}}","ttfbMs":24,"cls":0}""", Cookie(document), token);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(2, metrics.Records.Count);
        Assert.Contains(("jobdeck.browser.ttfb", 24, page, "anonymous", "unknown"), metrics.Records);
        Assert.Contains(("jobdeck.browser.cls", 0, page, "anonymous", "unknown"), metrics.Records);
    }

    [Theory]
    [InlineData("{\"page\":\"home\",\"ttfbMs\":24}", "invalid", "http://localhost", HttpStatusCode.BadRequest)]
    [InlineData("{\"page\":\"home\",\"ttfbMs\":24}", "valid", "https://cross-origin.test", HttpStatusCode.Forbidden)]
    [InlineData("{\"page\":\"/jobs/private\",\"ttfbMs\":24}", "valid", "http://localhost", HttpStatusCode.BadRequest)]
    [InlineData("{\"page\":\"settings\",\"wasm\":{\"durationMs\":30}}", "valid", "http://localhost", HttpStatusCode.BadRequest)]
    [InlineData("{\"page\":\"home\",\"ttfbMs\":\"NaN\"}", "valid", "http://localhost", HttpStatusCode.BadRequest)]
    [InlineData("{\"page\":\"home\",\"ttfbMs\":\"24\"}", "valid", "http://localhost", HttpStatusCode.BadRequest)]
    [InlineData("{\"page\":\"home\",\"ttfbMs\":-1}", "valid", "http://localhost", HttpStatusCode.BadRequest)]
    [InlineData("{\"page\":\"home\",\"ttfbMs\":90,\"fcpMs\":80}", "valid", "http://localhost", HttpStatusCode.BadRequest)]
    [InlineData("{\"page\":\"home\",\"assets\":{\"durationMs\":10,\"transferBytes\":0,\"cachedCount\":2,\"classifiableCount\":1}}", "valid", "http://localhost", HttpStatusCode.BadRequest)]
    [InlineData("{\"page\":\"home\",\"assets\":{\"durationMs\":10,\"transferBytes\":0,\"cachedCount\":-1,\"classifiableCount\":0}}", "valid", "http://localhost", HttpStatusCode.BadRequest)]
    [InlineData("{\"page\":\"jobs\",\"ttfbMs\":10,\"wasm\":{\"durationMs\":30}}", "valid", "http://localhost", HttpStatusCode.BadRequest)]
    [InlineData("{\"page\":\"home\",\"auth\":\"authenticated\",\"ttfbMs\":10}", "valid", "http://localhost", HttpStatusCode.BadRequest)]
    public async Task RejectedReportsRecordNothing(string body, string tokenMode, string origin, HttpStatusCode status)
    {
        await using var app = await CreateAppAsync();
        using var metrics = new MeterCapture();
        using var client = app.GetTestClient();
        var (cookie, token) = await IssueTokenAsync(client);
        using var response = await PostAsync(client, body, cookie, tokenMode == "valid" ? token : "bad", origin);

        Assert.Equal(status, response.StatusCode);
        Assert.Empty(metrics.Records);
    }

    [Theory]
    [InlineData("jobs")]
    [InlineData("other")]
    public async Task AuthenticatedStartupRecordsServerDerivedCacheRatioAndCategory(string page)
    {
        await using var app = await CreateAppAsync();
        using var metrics = new MeterCapture();
        using var client = app.GetTestClient();
        using var signIn = await client.GetAsync("/sign-in", TestContext.Current.CancellationToken);
        signIn.EnsureSuccessStatusCode();
        var authCookie = Cookie(signIn);
        var (cookie, token) = await IssueTokenAsync(client, authCookie);
        using var response = await PostAsync(client, $$"""
            {
                "page":"{{page}}",
                "wasm":{
                    "durationMs":300,
                    "framework":{"durationMs":175,"transferBytes":2400,"classifiableCount":4,"cachedCount":1}
                }
            }
            """, $"{authCookie}; {cookie}", token);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(4, metrics.Records.Count);
        Assert.Contains(("jobdeck.browser.wasm.startup", 300, page, "authenticated", "mixed"), metrics.Records);
        Assert.Contains(("jobdeck.browser.wasm.assets.cache_hit_ratio", 0.25, page, "authenticated", "mixed"), metrics.Records);
    }

    [Fact]
    public async Task EndpointLimitAppliesAcrossIndependentConnections()
    {
        await using var app = await CreateAppAsync();
        using var metrics = new MeterCapture();
        using var client = app.GetTestClient();
        var (cookie, token) = await IssueTokenAsync(client);
        const string report = """{"page":"home","ttfbMs":24}""";
        for (var i = 0; i < 600; i++)
        {
            using var accepted = await PostAsync(client, report, cookie, token, clientIp: $"192.0.2.{i % 12 + 1}");
            Assert.Equal(HttpStatusCode.NoContent, accepted.StatusCode);
        }
        using var rejected = await PostAsync(client, report, cookie, token, clientIp: "192.0.2.20");
        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        Assert.Equal(600, metrics.Records.Count);
    }

    [Fact]
    public async Task OversizedAndThrottledReportsDoNotRecord()
    {
        await using var app = await CreateAppAsync();
        using var metrics = new MeterCapture();
        using var client = app.GetTestClient();
        var (cookie, token) = await IssueTokenAsync(client);
        using var large = await PostAsync(client, new string(' ', 8193), cookie, token);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, large.StatusCode);
        using var chunked = await PostAsync(client, new string(' ', 8193), cookie, token, chunked: true);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, chunked.StatusCode);
        Assert.Empty(metrics.Records);

        var accepted = 0;
        for (var i = 0; i < 61; i++)
        {
            using var response = await PostAsync(client, """{"page":"home","ttfbMs":24}""", cookie, token);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                Assert.InRange(accepted, 1, 60);
                Assert.Equal(accepted, metrics.Records.Count);
                return;
            }
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            accepted++;
        }
        Assert.Fail("The per-client limit did not reject any reports.");
    }

    private static async Task<WebApplication> CreateAppAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie();
        builder.Services.AddAuthorization();
        builder.Services.AddRazorComponents().AddInteractiveWebAssemblyComponents();
        builder.Services.AddCascadingAuthenticationState();
        builder.Services.AddSingleton(new DemoLink("https://demo.example.test/"));
        builder.Services.AddMemoryCache();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<IUISessionStore, MemoryUISessionStore>();
        builder.Services.AddScoped<UIAuthenticationService>();
        builder.Services.AddScoped<AuthApiClient>();
        builder.Services.AddGrpcClient<AuthService.AuthServiceClient>(options => options.Address = new Uri("http://localhost"));
        builder.Services.AddAntiforgery(options => options.HeaderName = "X-CSRF-TOKEN");
        builder.Services.AddBrowserRum();
        var app = builder.Build();
        app.UseRouting();
        // TestServer has no network peer; populate the connection feature only inside this fixture.
        app.Use(async (context, next) =>
        {
            if (IPAddress.TryParse(context.Request.Headers["X-Test-Connection-IP"], out var peer))
            {
                context.Connection.RemoteIpAddress = peer;
            }
            await next(context);
        });
        app.UseBrowserRumLimits();
        app.UseAuthentication();
        app.UseBrowserRumValidation();
        app.UseAuthorization();
        app.UseAntiforgery();
        app.MapRazorComponents<App>().AddInteractiveWebAssemblyRenderMode().AddAdditionalAssemblies(typeof(JobIndex).Assembly);
        app.MapBrowserRum();
        app.MapGet("/sign-in", (HttpContext context) => context.SignInAsync(new ClaimsPrincipal(
            new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "test-user")], CookieAuthenticationDefaults.AuthenticationScheme))));
        app.MapGet("/token", (HttpContext context, IAntiforgery antiforgery) =>
            antiforgery.GetAndStoreTokens(context).RequestToken!);
        await app.StartAsync(TestContext.Current.CancellationToken);
        return app;
    }

    private static string Cookie(HttpResponseMessage response) => Assert.Single(response.Headers.GetValues("Set-Cookie")).Split(';', 2)[0];

    private static async Task<(string Cookie, string Token)> IssueTokenAsync(HttpClient client, string? authCookie = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/token");
        if (authCookie is not null)
        {
            request.Headers.Add("Cookie", authCookie);
        }
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
        return (Cookie(response), await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string body, string cookie, string token,
        string origin = "http://localhost", string? clientIp = null, bool chunked = false)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/rum/v1/metrics");
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Cookie", cookie);
        request.Headers.Add("X-CSRF-TOKEN", token);
        if (clientIp is not null)
        {
            request.Headers.Add("X-Test-Connection-IP", clientIp);
        }
        request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        if (chunked)
        {
            request.Headers.TransferEncodingChunked = true;
        }
        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private sealed class MeterCapture : IDisposable
    {
        private readonly MeterListener listener = new();

        public MeterCapture()
        {
            listener.InstrumentPublished = (instrument, publisher) =>
            {
                if (instrument.Meter.Name == "Jobdeck.BrowserRum")
                {
                    publisher.EnableMeasurementEvents(instrument);
                }
            };
            listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) =>
            {
                var dimensions = tags.ToArray().ToDictionary(tag => tag.Key, tag => (string)tag.Value!);
                Records.Enqueue((instrument.Name, value, dimensions["page"], dimensions["auth"], dimensions["cache"]));
            });
            listener.Start();
        }

        public ConcurrentQueue<(string Name, double Value, string Page, string Auth, string Cache)> Records { get; } = new();

        public void Dispose() => listener.Dispose();
    }
}
