using Kinshout.Api.Configuration;
using Kinshout.Api.Data;
using Kinshout.Api.Services.WhatsApp;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Kinshout.Api.Controllers;

[ApiController]
[Route("api/kinshasa/utilities")]
public sealed class KinshasaUtilitiesController(KinshoutDbContext db, IOptions<WhatsAppPublishingSettings> settings) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        var view = await KinshasaUtilityReader.ReadAsync(db, DateTime.UtcNow, settings.Value.TrafficMaxObservationAgeMinutes, ct);
        return Ok(view);
    }
}
