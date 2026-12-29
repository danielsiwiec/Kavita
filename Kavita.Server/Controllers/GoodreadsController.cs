using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Hangfire;
using Kavita.API.Services;
using Kavita.Models.Constants;
using Kavita.Models.DTOs.Goodreads;
using Kavita.Services.Goodreads;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kavita.Server.Controllers;

[Authorize(PolicyGroups.AdminPolicy)]
public class GoodreadsController(IGoodreadsService goodreadsService, IGoodreadsSyncService goodreadsSyncService) : BaseApiController
{
    /// <summary>
    /// The profile whose shelves are read
    /// </summary>
    [HttpGet("profile")]
    public async Task<ActionResult<GoodreadsProfileDto>> GetProfile()
    {
        return Ok(await goodreadsService.GetProfile(HttpContext.RequestAborted));
    }

    /// <summary>
    /// Checks whether Goodreads shows the shelves of the profile, and saves it when it does. An empty one removes the saved profile
    /// </summary>
    [HttpPost("profile")]
    public async Task<ActionResult<GoodreadsProfileDto>> UpdateProfile(UpdateGoodreadsProfileDto dto)
    {
        return Ok(await goodreadsService.UpdateProfile(dto.Profile, HttpContext.RequestAborted));
    }

    /// <summary>
    /// What is synced, how far the sync is, and how its last run went
    /// </summary>
    [HttpGet("sync")]
    public async Task<ActionResult<GoodreadsSyncDto>> GetSync()
    {
        return Ok(await goodreadsSyncService.GetStatus(HttpContext.RequestAborted));
    }

    /// <summary>
    /// Changes what is synced, and starts the sync in the background. Ratings and genres are turned off for Hardcover when they are turned on here
    /// </summary>
    [HttpPost("sync-settings")]
    public async Task<ActionResult<GoodreadsSyncDto>> UpdateSyncSettings(GoodreadsSyncSettingsDto dto)
    {
        await goodreadsService.UpdateSyncSettings(dto, HttpContext.RequestAborted);

        return await Sync();
    }

    /// <summary>
    /// Starts the sync in the background
    /// </summary>
    [HttpPost("sync")]
    public async Task<ActionResult<GoodreadsSyncDto>> Sync()
    {
        BackgroundJob.Enqueue<IGoodreadsSyncService>(service => service.Sync(CancellationToken.None));

        return Ok(await goodreadsSyncService.GetStatus(HttpContext.RequestAborted));
    }

    /// <summary>
    /// What the user did in Kavita that is still to be done on Goodreads
    /// </summary>
    [HttpGet("changes")]
    public async Task<ActionResult<GoodreadsChangesDto>> GetChanges()
    {
        return Ok(await goodreadsSyncService.GetChanges(HttpContext.RequestAborted));
    }

    /// <summary>
    /// The changes as a file for the import page of Goodreads
    /// </summary>
    [HttpGet("import-file")]
    public async Task<ActionResult> GetImportFile()
    {
        return File(Encoding.UTF8.GetBytes(await goodreadsSyncService.GetImportFile(HttpContext.RequestAborted)), "text/csv", GoodreadsImportFile.Name);
    }

    /// <summary>
    /// Hides a change
    /// </summary>
    [HttpPost("ignore")]
    public async Task<ActionResult<GoodreadsChangesDto>> Ignore(IgnoreGoodreadsChangeDto dto)
    {
        return Ok(await goodreadsSyncService.Ignore(dto, HttpContext.RequestAborted));
    }

    /// <summary>
    /// Shows all hidden changes again
    /// </summary>
    [HttpPost("stop-ignoring")]
    public async Task<ActionResult<GoodreadsChangesDto>> StopIgnoring()
    {
        return Ok(await goodreadsSyncService.StopIgnoring(HttpContext.RequestAborted));
    }
}
