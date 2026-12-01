using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using ui.Bff.Components;
using JobIndex = ui.Client.Components.Pages.JobPages.Index;

namespace UI.Tests;

public sealed class HomePageTests
{
    [Theory]
    [InlineData("https://localhost:8080/")]
    [InlineData("https://demo.example.com/")]
    [InlineData(null)]
    [InlineData("javascript:alert(1)")]
    public async Task HomeShowsOnlyConfiguredHttpDemoDestination(string? demoUrl)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Configuration["DEMO_URL"] = demoUrl;
        builder.Services.AddRazorComponents().AddInteractiveWebAssemblyComponents();
        builder.Services.AddAuthorization();
        builder.Services.AddCascadingAuthenticationState();
        await using var app = builder.Build();
        app.UseAntiforgery();
        app.MapRazorComponents<App>()
            .AddInteractiveWebAssemblyRenderMode()
            .AddAdditionalAssemblies(typeof(JobIndex).Assembly);
        await app.StartAsync(cancellationToken);

        using var client = app.GetTestClient();
        var html = await client.GetStringAsync("/", cancellationToken);

        Assert.Contains("Jobdeck can send HTTP requests only to the demo app.", html);
        if (demoUrl is null || demoUrl.StartsWith("javascript:", StringComparison.Ordinal))
        {
            Assert.DoesNotContain("to see the supported routes", html);
        }
        else
        {
            Assert.Contains($"href=\"{demoUrl}\">{demoUrl}</a>", html);
        }
    }
}
