using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Kavita.API.Database;
using Kavita.Models.DTOs.Goodreads;
using Kavita.Models.DTOs.Hardcover;
using Kavita.Models.Entities.Enums;
using Kavita.Services.BookSync;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Kavita.Services.Goodreads;

/// <summary>
/// Makes Want to Read in Kavita follow the shelf on Goodreads. The other direction is up to the user, see <see cref="GoodreadsToDoList"/>
/// </summary>
public sealed class GoodreadsWantToReadSync(IUnitOfWork unitOfWork, WantToReadList list, ILogger<GoodreadsWantToReadSync> logger)
{
    /// <param name="kavitaUserId"></param>
    /// <param name="shelves"></param>
    /// <param name="library"></param>
    /// <param name="state">The books that were looked up</param>
    /// <param name="result">How reading the shelves went</param>
    /// <param name="ct"></param>
    public async Task<GoodreadsShelvesDto> Sync(int kavitaUserId, GoodreadsShelves shelves, IList<LibraryBookDto> library, GoodreadsSyncState state,
        GoodreadsShelvesResult result, CancellationToken ct = default)
    {
        var plan = await CreatePlan(kavitaUserId, shelves, library, state, ct);
        await list.Change(kavitaUserId, plan, () => Save(new GoodreadsSharedShelfDto
        {
            KavitaUserId = kavitaUserId,
            GoodreadsUserId = shelves.UserId,
            Books = plan.Shared.ToList()
        }, ct), ct);

        logger.LogInformation("Synced Want to Read with Goodreads: {MatchCount} shelved books in the library, {AddedToKavita} series added and {RemovedFromKavita} removed in Kavita",
            plan.MatchCount, plan.SeriesToAdd.Count, plan.SeriesToRemove.Count);

        return new GoodreadsShelvesDto
        {
            RunUtc = DateTime.UtcNow,
            Result = result,
            ShelfCount = shelves.Books.Count(b => b.Status == TrackedBook.WantToRead),
            MatchCount = plan.MatchCount,
            AddedToKavita = plan.SeriesToAdd.Count,
            RemovedFromKavita = plan.SeriesToRemove.Count
        };
    }

    /// <summary>
    /// The next sync only adds, as it can't tell any more what was removed
    /// </summary>
    public Task Forget(CancellationToken ct = default) => Save(new GoodreadsSharedShelfDto(), ct);

    internal async Task<WantToReadPlan> CreatePlan(int kavitaUserId, GoodreadsShelves shelves, IList<LibraryBookDto> library, GoodreadsSyncState state, CancellationToken ct)
    {
        var shared = await LoadShared(kavitaUserId, shelves.UserId, ct);
        var tracked = shelves.IsComplete(TrackedBook.WantToRead) ? shelves.Books : [.. shelves.Books, .. GetUnseen(shelves, shared)];

        return WantToReadPlan.Create(await list.GetSeriesIds(kavitaUserId, ct), tracked, library, shared, book => state.GetBook(book.ChapterId)?.Id);
    }

    /// <summary>
    /// A book that was shelved before may be one of those Goodreads does not show, so it counts as still there
    /// </summary>
    private static IEnumerable<TrackedBook> GetUnseen(GoodreadsShelves shelves, List<ShelvedBookDto> shared)
    {
        var seen = shelves.Books.Select(b => b.BookId).ToHashSet();

        return shared
            .Select(b => b.BookId)
            .Distinct()
            .Where(id => !seen.Contains(id))
            .Select(id => new TrackedBook { Id = id, BookId = id, Status = TrackedBook.WantToRead, Title = string.Empty, Authors = [], HasDetails = false });
    }

    /// <returns>Nothing when either account is another one than last time</returns>
    private async Task<List<ShelvedBookDto>> LoadShared(int kavitaUserId, int goodreadsUserId, CancellationToken ct)
    {
        var setting = await unitOfWork.DataContext.ServerSetting
            .Where(s => s.Key == ServerSettingKey.GoodreadsSharedShelf)
            .Select(s => s.Value)
            .SingleAsync(ct);
        var shared = JsonSerializer.Deserialize<GoodreadsSharedShelfDto>(setting)!;

        return shared.KavitaUserId == kavitaUserId && shared.GoodreadsUserId == goodreadsUserId ? shared.Books : [];
    }

    private Task Save(GoodreadsSharedShelfDto shared, CancellationToken ct)
    {
        return unitOfWork.SettingsRepository.UpdateSettingAsync(ServerSettingKey.GoodreadsSharedShelf, JsonSerializer.Serialize(shared), ct);
    }
}
