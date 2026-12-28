using System.Collections.Generic;
using System.Threading.Tasks;
using Kavita.API.Services.Reading;
using Kavita.Models.DTOs.Progress;
using Microsoft.AspNetCore.Mvc;

namespace Kavita.Server.Controllers;

/// <summary>
/// How far the user really is in the books in progress
/// </summary>
public class BookProgressController(IBookProgressService bookProgressService) : BaseApiController
{
    [HttpGet]
    public async Task<ActionResult<IList<BookProgressDto>>> GetInProgress()
    {
        return Ok(await bookProgressService.GetInProgress(UserId, HttpContext.RequestAborted));
    }
}
