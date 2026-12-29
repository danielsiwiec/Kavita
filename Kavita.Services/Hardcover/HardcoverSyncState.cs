using System;
using System.Collections.Generic;
using System.Linq;
using Kavita.Models.DTOs.Hardcover;
using Kavita.Services.BookSync;

namespace Kavita.Services.Hardcover;

/// <inheritdoc/>
public sealed record HardcoverSyncState : BookSyncState
{
    /// <summary>
    /// How the last sync of Want to Read went
    /// </summary>
    public HardcoverWantToReadDto? WantToRead { get; set; }
    /// <summary>
    /// Percentages Hardcover knows about by Chapter Id, whether it took them or already was further along
    /// </summary>
    public Dictionary<int, float> SentProgress { get; init; } = [];
    /// <summary>
    /// The account on Hardcover <see cref="SentProgress"/> is about
    /// </summary>
    public int ProgressUserId { get; set; }
    /// <summary>
    /// How sending progress went the last time there was something to send
    /// </summary>
    public HardcoverProgressDto? Progress { get; set; }
    /// <summary>
    /// Highlights Hardcover knows about by Annotation Id
    /// </summary>
    public Dictionary<int, SentHighlight> SentHighlights { get; init; } = [];
    /// <summary>
    /// The account on Hardcover <see cref="SentHighlights"/> is about
    /// </summary>
    public int HighlightsUserId { get; set; }
    /// <summary>
    /// How sending highlights went the last time there was something to send
    /// </summary>
    public HardcoverHighlightsDto? Highlights { get; set; }

    public override string? GetLink(int chapterId) => GetBook(chapterId) is { } book ? BookLink.HardcoverUrl + book.Slug : null;

    /// <returns>Null for another highlight that got the same Id, as after restoring a backup of the database</returns>
    public SentHighlight? GetSentHighlight(HighlightDto highlight)
    {
        return SentHighlights.TryGetValue(highlight.Id, out var sent) && sent.ChapterId == highlight.ChapterId ? sent : null;
    }

    public override void ForgetAllExcept(IList<LibraryBookDto> books)
    {
        base.ForgetAllExcept(books);
        KeepOnly(SentProgress, books.Select(b => b.ChapterId).ToHashSet());
        ForgetHighlightsExcept(books);
    }

    public void ForgetHighlightsExcept(IList<LibraryBookDto> books)
    {
        var chapterIds = books.Select(b => b.ChapterId).ToHashSet();
        KeepOnly(SentHighlights, SentHighlights.Where(h => chapterIds.Contains(h.Value.ChapterId)).Select(h => h.Key).ToHashSet());
    }
}

/// <param name="ChapterId"></param>
/// <param name="QuoteId">Null when the user wrote the same quote on Hardcover, which is left alone</param>
/// <param name="Hash">Of the text and note Hardcover got</param>
public sealed record SentHighlight(int ChapterId, int? QuoteId, string Hash);
