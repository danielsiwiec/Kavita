using System.Threading.Tasks;
using Kavita.API.Services;
using Kavita.Common;
using Kavita.Models.Constants;
using Kavita.Models.DTOs.Koreader;
using Kavita.Server.Attributes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Kavita.Server.Controllers;

/// <summary>
/// Highlights from the KOReader plugin in KOReader/kavitahighlights.koplugin, next to <see cref="KoreaderController"/>
/// </summary>
[Route("api/koreader")]
public class KoreaderHighlightController(IKoreaderHighlightService highlightService, ILogger<KoreaderHighlightController> logger)
    : BaseApiController
{
    /// <summary>
    /// Saves new and changed highlights of a book, and removes deleted ones
    /// </summary>
    /// <param name="apiKey"></param>
    /// <param name="request"></param>
    /// <returns></returns>
    [HttpPut("{apiKey}/syncs/highlights")]
    [DisallowRole(PolicyConstants.ReadOnlyRole)]
    public async Task<ActionResult<KoreaderHighlightsResultDto>> SaveHighlights(string apiKey, KoreaderHighlightsDto request)
    {
        try
        {
            return Ok(await highlightService.Save(request, UserId, HttpContext.RequestAborted));
        }
        catch (KavitaException ex)
        {
            logger.LogDebug(ex, "Koreader error saving highlights for User ({UserName})", Username);

            return BadRequest(ex.Message);
        }
    }
}
