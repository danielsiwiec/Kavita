using System.Threading;
using System.Threading.Tasks;
using Kavita.Common;
using Kavita.Models.DTOs.Koreader;

namespace Kavita.API.Services;

public interface IKoreaderHighlightService
{
    /// <summary>
    /// Saves highlights made in KOReader as Kavita's own, and removes those deleted there. Never touches others
    /// </summary>
    /// <exception cref="KavitaException">The book is not in Kavita, or not an EPUB</exception>
    Task<KoreaderHighlightsResultDto> Save(KoreaderHighlightsDto dto, int userId, CancellationToken ct = default);
}
