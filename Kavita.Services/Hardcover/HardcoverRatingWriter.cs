using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Kavita.API.Repositories;
using Kavita.Models.DTOs.Hardcover;

namespace Kavita.Services.Hardcover;

/// <summary>
/// Gives library books their average rating on Hardcover, and links to their page there
/// </summary>
public sealed class HardcoverRatingWriter(ILibraryBookRepository libraryBookRepository, HardcoverStateFile stateFile)
{
    /// <param name="userId">Whose ratings to write</param>
    /// <param name="series">All books of a series</param>
    /// <param name="state"></param>
    /// <param name="ct"></param>
    public async Task Write(int userId, List<LibraryBookDto> series, HardcoverSyncState state, CancellationToken ct)
    {
        if (!series.Exists(b => state.GetBook(b.ChapterId) != null)) return;

        var hasWritten = await WriteRatings(userId, series, state, ct);
        hasWritten |= await WriteLinks(series, state, ct);
        if (hasWritten) await stateFile.Save(state, ct);
    }

    /// <summary>
    /// Every book gets its own rating, and the series gets the average of them
    /// </summary>
    /// <returns>Whether the state has changed</returns>
    private async Task<bool> WriteRatings(int userId, List<LibraryBookDto> series, HardcoverSyncState state, CancellationToken ct)
    {
        var seriesId = series[0].SeriesId;
        var found = series
            .Select(b => (b.ChapterId, state.GetBook(b.ChapterId)?.Rating))
            .Where(b => b.Rating != null)
            .ToDictionary(b => b.ChapterId, b => b.Rating!.Value);
        if (found.Count == 0) return false;

        var current = await libraryBookRepository.GetRatingsAsync(userId, seriesId, ct);
        var hasWritten = false;

        foreach (var (chapterId, rating) in found)
        {
            if (!CanWrite(rating, current.Chapters, state.ChapterRatings, chapterId)) continue;

            await libraryBookRepository.SetChapterRatingAsync(userId, seriesId, chapterId, rating, ct);
            state.ChapterRatings[chapterId] = rating;
            hasWritten = true;
        }

        var seriesRating = (float) Math.Round(found.Values.Average(), 2);
        if (!CanWrite(seriesRating, current.Series, state.SeriesRatings, seriesId)) return hasWritten;

        await libraryBookRepository.SetSeriesRatingAsync(userId, seriesId, seriesRating, ct);
        state.SeriesRatings[seriesId] = seriesRating;
        return true;
    }

    /// <summary>
    /// Kavita shows web links next to the rating. A scan resets those of a book to what the file has, so every run checks them
    /// </summary>
    private async Task<bool> WriteLinks(List<LibraryBookDto> series, HardcoverSyncState state, CancellationToken ct)
    {
        var seriesId = series[0].SeriesId;
        var current = await libraryBookRepository.GetWebLinksAsync(seriesId, ct);

        foreach (var (chapterId, webLinks) in current.Chapters)
        {
            var link = GetLink(chapterId, state);
            if (link == null || link == BookLink.Find(webLinks)) continue;

            await libraryBookRepository.SetChapterWebLinksAsync(chapterId, BookLink.Set(webLinks, link), ct);
        }

        // In a series of several books, each has the link on its own page. Copies of a book have the same title
        var isOneBook = series.DistinctBy(b => b.Title).Count() == 1;
        var seriesLink = isOneBook ? series.Select(b => GetLink(b.ChapterId, state)).FirstOrDefault(l => l != null) : null;
        return await WriteSeriesLink(seriesId, current.Series, seriesLink, state, ct);
    }

    /// <summary>
    /// Scans leave the links of a series alone, so a missing or different one was changed by the user
    /// </summary>
    private async Task<bool> WriteSeriesLink(int seriesId, string webLinks, string? link, HardcoverSyncState state, CancellationToken ct)
    {
        var currentLink = BookLink.Find(webLinks);
        if (currentLink == link || currentLink != state.SeriesLinks.GetValueOrDefault(seriesId)) return false;

        await libraryBookRepository.SetSeriesWebLinksAsync(seriesId, BookLink.Set(webLinks, link), ct);
        if (link == null) state.SeriesLinks.Remove(seriesId);
        else state.SeriesLinks[seriesId] = link;
        return true;
    }

    private static string? GetLink(int chapterId, HardcoverSyncState state)
    {
        return state.GetBook(chapterId) is { } book ? BookLink.HardcoverUrl + book.Slug : null;
    }

    /// <summary>
    /// What the user rated stays, and what the user cleared stays empty
    /// </summary>
    private static bool CanWrite(float rating, Dictionary<int, float> current, Dictionary<int, float> written, int id)
    {
        var hasWritten = written.TryGetValue(id, out var writtenRating);
        if (!current.TryGetValue(id, out var currentRating)) return !hasWritten;

        return !IsSame(currentRating, rating) && ((hasWritten && IsSame(currentRating, writtenRating)) || !IsGivenByUser(currentRating));
    }

    /// <summary>
    /// Kavita lets users give whole and half stars. Anything in between is an average from somewhere
    /// </summary>
    private static bool IsGivenByUser(float rating) => IsSame(rating * 2, (float) Math.Round(rating * 2));

    private static bool IsSame(float a, float b) => Math.Abs(a - b) < 0.001f;
}
