using System.Threading.Tasks;
using Kavita.API.Services;
using Kavita.Models.Constants;
using Kavita.Models.DTOs.Dashboard;
using Kavita.Server.Attributes;
using Microsoft.AspNetCore.Mvc;

namespace Kavita.Server.Controllers;

/// <summary>
/// The smart filters Kavita makes from the most popular genres
/// </summary>
public class AutoSmartFilterController(IAutoSmartFilterService autoSmartFilterService) : BaseApiController
{
    [HttpGet]
    public async Task<ActionResult<AutoSmartFilterDto>> GetSettings()
    {
        return Ok(await autoSmartFilterService.GetSettings(UserId, HttpContext.RequestAborted));
    }

    /// <summary>
    /// Turning it on deletes all smart filters of the authenticated user
    /// </summary>
    [HttpPost]
    [DisallowRole(PolicyConstants.ReadOnlyRole)]
    public async Task<ActionResult<AutoSmartFilterDto>> UpdateSettings(AutoSmartFilterDto dto)
    {
        await autoSmartFilterService.UpdateSettings(UserId, dto, HttpContext.RequestAborted);

        return Ok(await autoSmartFilterService.GetSettings(UserId, HttpContext.RequestAborted));
    }
}
