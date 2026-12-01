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
    [InlineData("https://demo.dev.localhost:8080/")]
    [InlineData("https://demo.example.com/")]
    public async Task HomeShowsConfiguredDemoDestination(string demoUrl)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton(new DemoLink(demoUrl));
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
        Assert.Contains($"href=\"{demoUrl}\">{demoUrl}</a>", html);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("javascript:alert(1)")]
    public void InvalidDemoUrlIsRejected(string? demoUrl)
    {
        var error = Assert.Throws<InvalidOperationException>(() => new DemoLink(demoUrl));
        Assert.Contains("DEMO_URL", error.Message);
    }
}
