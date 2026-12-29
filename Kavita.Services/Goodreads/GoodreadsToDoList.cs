using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Kavita.Models.DTOs.Goodreads;
using Kavita.Models.DTOs.Hardcover;
using Kavita.Services.BookSync;

namespace Kavita.Services.Goodreads;

/// <summary>
/// Compares Kavita with the shelves on Goodreads. Nothing but a browser the user is signed in with can change these, so what is missing
/// there becomes a list for the user. A change leaves the list by itself once the shelves show it
/// </summary>
public sealed class GoodreadsToDoList(ReadingProgressReader progressReader, GoodreadsWantToReadSync wantToReadSync)
{
    /// <param name="kavitaUserId"></param>
    /// <param name="settings"></param>
    /// <param name="library"></param>
    /// <param name="state">With the shelves as they were last read</param>
    /// <param name="ct"></param>
    /// <returns>Also those the user ignores</returns>
    public async Task<List<GoodreadsToDo>> Get(int kavitaUserId, GoodreadsSettingsDto settings, IList<LibraryBookDto> library, GoodreadsSyncState state, CancellationToken ct = default)
    {
        if (state.LastShelves is not { } shelves || shelves.UserId != settings.UserId) return [];

        var progress = settings.SyncProgress ? await GetProgress(kavitaUserId, shelves, library, state, ct) : [];
        // Reading a book takes it off Want to Read
        var moving = progress.Select(t => t.Change.BookId).ToHashSet();
        var wantToRead = settings.SyncWantToRead ? await GetWantToRead(kavitaUserId, shelves, library, state, ct) : [];

        return [.. progress, .. wantToRead.Where(t => !moving.Contains(t.Change.BookId))];
    }

    private async Task<List<GoodreadsToDo>> GetProgress(int kavitaUserId, GoodreadsShelves shelves, IList<LibraryBookDto> library, GoodreadsSyncState state, CancellationToken ct)
    {
        var books = library.ToDictionary(b => b.ChapterId);
        var entries = TrackedBook.FindInLibrary(shelves.Books, library, id => state.GetBook(id)?.Id);
        var changes = new List<GoodreadsToDo>();

        // The library can have several copies of a book. Those that are not on Goodreads, like magazines, are left out
        foreach (var copies in (await progressReader.Read(kavitaUserId, ct))
            .Where(p => books.ContainsKey(p.ChapterId))
            .GroupBy(p => state.GetBook(p.ChapterId)?.Id ?? entries[p.ChapterId].FirstOrDefault()?.BookId)
            .Where(c => c.Key != null))
        {
            var progress = copies.MaxBy(c => c.Percentage)!;
            var status = progress.IsFinished ? TrackedBook.Read : TrackedBook.CurrentlyReading;
            // The user may have several editions there
            var entry = copies.SelectMany(c => entries[c.ChapterId]).MaxBy(e => e.Status);
            // Having a look at a book does not undo that it was read
            if (entry?.Status >= status) continue;

            changes.Add(Create(entry?.BookId ?? copies.Key!.Value, progress.IsFinished ? GoodreadsChangeKind.Read : GoodreadsChangeKind.CurrentlyReading,
                books[progress.ChapterId], shelves, state, progress.FinishedOn));
        }

        return changes;
    }

    private async Task<List<GoodreadsToDo>> GetWantToRead(int kavitaUserId, GoodreadsShelves shelves, IList<LibraryBookDto> library, GoodreadsSyncState state, CancellationToken ct)
    {
        var plan = await wantToReadSync.CreatePlan(kavitaUserId, shelves, library, state, ct);
        var toAdd = plan.BooksToAdd.Select(book => Create(book.BookId, GoodreadsChangeKind.WantToRead,
            library.First(b => b.SeriesId == book.SeriesId && state.GetBook(b.ChapterId)?.Id == book.BookId), shelves, state));
        var toRemove = plan.BooksToRemove.Select(b => new GoodreadsToDo(null, new GoodreadsChangeDto
        {
            BookId = b.Tracked.BookId,
            Kind = GoodreadsChangeKind.Remove,
            Title = b.Tracked.Title.Length > 0 ? b.Tracked.Title : library.First(l => l.SeriesId == b.Book.SeriesId).SeriesName,
            Author = b.Tracked.Authors.FirstOrDefault(),
            Url = GetUrl(b.Tracked.BookId, shelves)
        }));

        return [.. toAdd, .. toRemove];
    }

    private static GoodreadsToDo Create(int bookId, GoodreadsChangeKind kind, LibraryBookDto book, GoodreadsShelves shelves, GoodreadsSyncState state, DateOnly? finishedOn = null)
    {
        var found = state.GetBook(book.ChapterId);

        return new GoodreadsToDo(book.ChapterId, new GoodreadsChangeDto
        {
            BookId = bookId,
            Kind = kind,
            Title = string.IsNullOrWhiteSpace(book.Title) ? book.SeriesName : book.Title,
            Author = book.Authors.FirstOrDefault(),
            Url = GetUrl(bookId, shelves),
            FinishedOn = finishedOn,
            // Importing another edition than the shelved one would add the book a second time
            Isbn = found?.Id == bookId ? found.Isbn : null
        });
    }

    /// <summary>
    /// A shelved book without a cover does not tell which one it is
    /// </summary>
    private static string GetUrl(int bookId, GoodreadsShelves shelves)
    {
        return bookId > 0 ? $"{BookLink.GoodreadsUrl}{bookId}" : $"https://www.goodreads.com/review/list/{shelves.UserId}?shelf=to-read";
    }
}

/// <param name="ChapterId">Null when it is only about the shelf</param>
/// <param name="Change"></param>
public sealed record GoodreadsToDo(int? ChapterId, GoodreadsChangeDto Change);
