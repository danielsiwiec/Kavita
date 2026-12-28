using System.Threading;
using System.Threading.Tasks;
using Hangfire;
using Kavita.API.Services;
using Kavita.Models.Constants;
using Kavita.Models.DTOs.Hardcover;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kavita.Server.Controllers;

[Authorize(PolicyGroups.AdminPolicy)]
public class HardcoverController(IHardcoverService hardcoverService, IHardcoverSyncService hardcoverSyncService) : BaseApiController
{
    /// <summary>
    /// Whether an API key is saved. The key itself is never returned
    /// </summary>
    [HttpGet("key")]
    public async Task<ActionResult<HardcoverKeyDto>> GetKey()
    {
        return Ok(await hardcoverService.GetKey(HttpContext.RequestAborted));
    }

    /// <summary>
    /// Checks the API key with Hardcover, and saves it when it works. An empty one removes the saved key
    /// </summary>
    [HttpPost("key")]
    public async Task<ActionResult<HardcoverKeyDto>> UpdateKey(UpdateHardcoverKeyDto dto)
    {
        return Ok(await hardcoverService.UpdateKey(dto.ApiKey, HttpContext.RequestAborted));
    }

    /// <summary>
    /// Checks the saved API key with Hardcover
    /// </summary>
    [HttpPost("check-key")]
    public async Task<ActionResult<HardcoverKeyDto>> CheckKey()
    {
        return Ok(await hardcoverService.CheckKey(HttpContext.RequestAborted));
    }

    /// <summary>
    /// What is synced, how far the sync is, and how its last run went
    /// </summary>
    [HttpGet("sync")]
    public async Task<ActionResult<HardcoverSyncDto>> GetSync()
    {
        return Ok(await hardcoverSyncService.GetStatus(HttpContext.RequestAborted));
    }

    /// <summary>
    /// Changes what is synced, and starts the sync in the background
    /// </summary>
    [HttpPost("sync-settings")]
    public async Task<ActionResult<HardcoverSyncDto>> UpdateSyncSettings(HardcoverSyncSettingsDto dto)
    {
        await hardcoverService.UpdateSyncSettings(dto, HttpContext.RequestAborted);

        return await Sync();
    }

    /// <summary>
    /// Starts the sync in the background
    /// </summary>
    [HttpPost("sync")]
    public async Task<ActionResult<HardcoverSyncDto>> Sync()
    {
        BackgroundJob.Enqueue<IHardcoverSyncService>(service => service.Sync(CancellationToken.None));

        return Ok(await hardcoverSyncService.GetStatus(HttpContext.RequestAborted));
    }
}
