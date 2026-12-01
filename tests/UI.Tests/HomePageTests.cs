using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using ui.Bff.Components;
using JobIndex = ui.Client.Components.Pages.JobPages.Index;

namespace UI.Tests;

public sealed class HomePageTests
{
    [Fact]
    public async Task HomeShowsDemoDestinationAndRestriction()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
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
        Assert.Contains("href=\"https://demo.jobdeck.app.air-hand.com/\">https://demo.jobdeck.app.air-hand.com/</a>", html);
    }
}
