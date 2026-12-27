using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

namespace ui.Client.Telemetry;

public sealed class BrowserRumStartup : ComponentBase
{
    [Inject] private IServiceProvider Services { get; set; } = default!;

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender || !OperatingSystem.IsBrowser())
        {
            return;
        }

        try
        {
            var js = Services.GetRequiredService<IJSRuntime>();
            await js.InvokeVoidAsync("jobdeckRum.firstInteractiveRender");
        }
        catch (JSException)
        {
            // RUM is best effort; the script may be unavailable.
        }
    }
}
