using Jobdeck.Rum.V1.Controllers;
using Jobdeck.Rum.V1.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ui.Bff.Telemetry;

namespace ui.Bff.Endpoints;

[AllowAnonymous]
public sealed class BrowserRumController(BrowserRumMetrics metrics) : DefaultApiController
{
    public override Task<IActionResult> ReportBrowserMetrics(
        [FromHeader(Name = "X-CSRF-TOKEN")] string X_CSRF_TOKEN,
        [FromBody] BrowserMetrics browserMetrics)
    {
        IActionResult result = metrics.TryRecord(browserMetrics, User.Identity?.IsAuthenticated == true)
            ? NoContent()
            : BadRequest();
        return Task.FromResult(result);
    }
}
