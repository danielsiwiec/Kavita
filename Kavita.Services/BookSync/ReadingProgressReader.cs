using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Kavita.API.Repositories;
using Kavita.API.Services.Reading;
using Kavita.Models.DTOs.Hardcover;

namespace Kavita.Services.BookSync;

/// <summary>
/// Tells which books the user is reading, how far they are, and which they finished
/// </summary>
public sealed class ReadingProgressReader(ILibraryBookRepository repository, IBookProgressService bookProgressService)
{
    /// <summary>
    /// Having a look at a book does not mean reading it
    /// </summary>
    private const float MinPercentage = 1;
    private const float Finished = 100;

    public async Task<List<ReadingProgress>> Read(int userId, CancellationToken ct = default)
    {
        var percentages = (await bookProgressService.GetInProgress(userId, ct))
            .DistinctBy(p => p.ChapterId)
            .ToDictionary(p => p.ChapterId, p => p.Percentage);

        return (await repository.GetReadBooksAsync(userId, ct))
            .Select(b => ToProgress(b, percentages.TryGetValue(b.ChapterId, out var percentage) ? percentage : b.PagesRead / (float) b.Pages))
            .Where(b => b.Percentage >= MinPercentage)
            .ToList();
    }

    private static ReadingProgress ToProgress(ReadBookDto book, float share)
    {
        if (book.PagesRead < book.Pages)
        {
            return new ReadingProgress(book.ChapterId, Math.Min(MathF.Round(share * Finished, 1), Finished - 0.1f), DateOnly.FromDateTime(book.Started), null);
        }

        // Without a day it was finished, the first one is when it was marked as read
        return book.Finished is { } finished
            ? new ReadingProgress(book.ChapterId, Finished, DateOnly.FromDateTime(book.Started), DateOnly.FromDateTime(finished))
            : new ReadingProgress(book.ChapterId, Finished, null, null);
    }
}

/// <param name="ChapterId"></param>
/// <param name="Percentage">From 0 to 100, which only a finished book has</param>
/// <param name="StartedOn"></param>
/// <param name="FinishedOn">Null when the book is not finished, or was only marked as read</param>
public sealed record ReadingProgress(int ChapterId, float Percentage, DateOnly? StartedOn, DateOnly? FinishedOn)
{
    public bool IsFinished => Percentage >= 100;
}
