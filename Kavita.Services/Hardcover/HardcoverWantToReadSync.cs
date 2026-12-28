using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Flurl.Http;
using Kavita.API.Database;
using Kavita.Common;
using Kavita.Models.DTOs.Hardcover;
using Kavita.Models.Entities.Enums;
using Kavita.Models.Entities.User;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Kavita.Services.Hardcover;

/// <summary>
/// Keeps Want to Read the same in Kavita and on Hardcover
/// </summary>
public sealed class HardcoverWantToReadSync(IUnitOfWork unitOfWork, HardcoverShelf shelf, ILogger<HardcoverWantToReadSync> logger)
{
    /// <param name="apiKey"></param>
    /// <param name="userId">Whose list in Kavita</param>
    /// <param name="library"></param>
    /// <param name="state">The books that were looked up</param>
    /// <param name="ct"></param>
    public async Task<HardcoverWantToReadDto> Sync(string apiKey, int userId, IList<LibraryBookDto> library, HardcoverSyncState state, CancellationToken ct)
    {
        try
        {
            var tracked = await shelf.Read(apiKey, ct);
            var shared = await LoadShared(userId, tracked.UserId, ct);
            if (tracked.Books.Count == 0 && shared.Books.Count > 0)
            {
                logger.LogWarning("Hardcover showed no books at all, so Want to Read was not changed");
                return new HardcoverWantToReadDto { RunUtc = DateTime.UtcNow, Result = HardcoverWantToReadResult.EmptyLibrary };
            }

            return await Sync(apiKey, tracked, shared, library, state, ct);
        }
        catch (Exception ex) when (HardcoverClient.IsFailure(ex))
        {
            logger.LogError(ex, "Could not read the shelf on Hardcover, so Want to Read was not changed: {Message}", ex.Message);
            return new HardcoverWantToReadDto { RunUtc = DateTime.UtcNow, Result = await GetResult(ex) };
        }
    }

    /// <summary>
    /// The next sync only adds, as it can't tell any more what was removed
    /// </summary>
    public Task Forget(CancellationToken ct = default) => Save(new HardcoverSharedShelfDto(), ct);

    private async Task<HardcoverWantToReadDto> Sync(string apiKey, TrackedBooks tracked, HardcoverSharedShelfDto shared, IList<LibraryBookDto> library,
        HardcoverSyncState state, CancellationToken ct)
    {
        var listed = await unitOfWork.DataContext.AppUser
            .Where(u => u.Id == shared.KavitaUserId)
            .SelectMany(u => u.WantToRead)
            .Select(w => w.SeriesId)
            .ToHashSetAsync(ct);
        var plan = WantToReadPlan.Create(listed, tracked.Books, library, shared.Books, book => state.GetBook(book.ChapterId)?.Id);

        shared = shared with { Books = plan.Shared.ToList() };
        await ChangeKavita(plan, shared, ct);
        var (added, removed, failure) = await ChangeHardcover(apiKey, plan, shared, ct);

        logger.LogInformation(
            "Synced Want to Read with Hardcover: {MatchCount} shelved books in the library, {AddedToKavita} series added and {RemovedFromKavita} removed in Kavita, {AddedToHardcover} books added and {RemovedFromHardcover} removed on Hardcover",
            plan.MatchCount, plan.SeriesToAdd.Count, plan.SeriesToRemove.Count, added, removed);

        return new HardcoverWantToReadDto
        {
            RunUtc = DateTime.UtcNow,
            Result = failure == null ? HardcoverWantToReadResult.Success : await GetResult(failure),
            ShelfCount = tracked.Books.Count(b => b.Status == TrackedBook.WantToRead),
            MatchCount = plan.MatchCount,
            AddedToKavita = plan.SeriesToAdd.Count,
            RemovedFromKavita = plan.SeriesToRemove.Count,
            AddedToHardcover = added,
            RemovedFromHardcover = removed
        };
    }

    private async Task ChangeKavita(WantToReadPlan plan, HardcoverSharedShelfDto shared, CancellationToken ct)
    {
        if (plan.SeriesToAdd.Count > 0 || plan.SeriesToRemove.Count > 0)
        {
            // Another user loaded earlier would still have the old list
            unitOfWork.DataContext.ChangeTracker.Clear();
            var user = await unitOfWork.DataContext.AppUser.Include(u => u.WantToRead).SingleAsync(u => u.Id == shared.KavitaUserId, ct);
            user.WantToRead = user.WantToRead
                .Where(w => !plan.SeriesToRemove.Contains(w.SeriesId))
                .Concat(plan.SeriesToAdd.Select(id => new AppUserWantToRead { SeriesId = id }))
                .ToList();
        }

        // Saves the list as well, so the two never disagree
        await Save(shared, ct);
        if (unitOfWork.HasChanges()) await unitOfWork.CommitAsync(ct);
    }

    /// <summary>
    /// Remembers every change right away. What fails is tried again by the next run
    /// </summary>
    private async Task<(int Added, int Removed, Exception? Failure)> ChangeHardcover(string apiKey, WantToReadPlan plan, HardcoverSharedShelfDto shared, CancellationToken ct)
    {
        var added = 0;
        var removed = 0;
        try
        {
            foreach (var (book, tracked) in plan.BooksToRemove)
            {
                await shelf.Remove(apiKey, tracked, ct);
                shared.Books.Remove(book);
                await Save(shared, ct);
                removed++;
            }

            foreach (var book in plan.BooksToAdd)
            {
                await shelf.AddToWantToRead(apiKey, book.BookId, ct);
                shared.Books.Add(book);
                await Save(shared, ct);
                added++;
            }

            return (added, removed, null);
        }
        catch (Exception ex) when (HardcoverClient.IsFailure(ex))
        {
            logger.LogError(ex, "Could not change the shelf on Hardcover, the next run tries again: {Message}", ex.Message);
            return (added, removed, ex);
        }
    }

    /// <returns>Nothing when either account is another one than last time</returns>
    private async Task<HardcoverSharedShelfDto> LoadShared(int kavitaUserId, int hardcoverUserId, CancellationToken ct)
    {
        var setting = await unitOfWork.DataContext.ServerSetting
            .Where(s => s.Key == ServerSettingKey.HardcoverSharedShelf)
            .Select(s => s.Value)
            .SingleAsync(ct);
        var shared = JsonSerializer.Deserialize<HardcoverSharedShelfDto>(setting)!;

        return shared.KavitaUserId == kavitaUserId && shared.HardcoverUserId == hardcoverUserId
            ? shared
            : new HardcoverSharedShelfDto { KavitaUserId = kavitaUserId, HardcoverUserId = hardcoverUserId };
    }

    private Task Save(HardcoverSharedShelfDto shared, CancellationToken ct)
    {
        return unitOfWork.SettingsRepository.UpdateSettingAsync(ServerSettingKey.HardcoverSharedShelf, JsonSerializer.Serialize(shared), ct);
    }

    private static async Task<HardcoverWantToReadResult> GetResult(Exception ex)
    {
        return await HardcoverClient.IsMissingPermission(ex) ? HardcoverWantToReadResult.MissingPermission : HardcoverWantToReadResult.Failed;
    }
}
