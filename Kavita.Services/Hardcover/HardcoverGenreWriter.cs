using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Kavita.API.Repositories;
using Kavita.Common.Extensions;
using Kavita.Models.DTOs.Hardcover;

namespace Kavita.Services.Hardcover;

/// <summary>
/// Replaces the genres of library books with those on Hardcover, and puts the original ones back
/// </summary>
public sealed class HardcoverGenreWriter(ILibraryBookRepository libraryBookRepository, HardcoverStateFile stateFile)
{
    /// <param name="seriesId"></param>
    /// <param name="picker">Without one, everything gets its original genres back</param>
    /// <param name="state"></param>
    /// <param name="ct"></param>
    public async Task Write(int seriesId, GenrePicker? picker, HardcoverSyncState state, CancellationToken ct)
    {
        var current = await libraryBookRepository.GetGenresAsync(seriesId, ct);

        foreach (var (chapterId, genres) in current.Chapters)
        {
            await Replace(state.ChapterGenres, chapterId, genres, Pick([chapterId]), state,
                (titles, isLocked) => libraryBookRepository.SetChapterGenresAsync(chapterId, titles, isLocked, ct), ct);
        }

        await Replace(state.SeriesGenres, seriesId, current.Series, Pick(current.Chapters.Keys), state,
            (titles, isLocked) => libraryBookRepository.SetSeriesGenresAsync(seriesId, titles, isLocked, ct), ct);
        return;

        List<string> Pick(IEnumerable<int> chapterIds) => picker?.Pick(chapterIds.Select(id => state.GetBook(id)?.Genres ?? [])) ?? [];
    }

    /// <summary>
    /// The new genres are locked, or the next scan would replace them. Those the user locked stay
    /// </summary>
    private async Task Replace(Dictionary<int, ReplacedGenres> replaced, int id, GenresDto current, List<string> genres, HardcoverSyncState state,
        Func<IList<string>, bool, Task> write, CancellationToken ct)
    {
        var earlier = replaced.GetValueOrDefault(id);
        var isUnchanged = earlier != null && IsSame(earlier.Written, current.Titles);

        if (!isUnchanged && (current.IsLocked || genres.Count == 0))
        {
            if (replaced.Remove(id)) await stateFile.Save(state, ct);
            return;
        }

        var original = isUnchanged ? earlier!.Original : current.Titles.ToList();
        if (genres.Count == 0)
        {
            await write(original, false);
            replaced.Remove(id);
            await stateFile.Save(state, ct);
            return;
        }

        if (current.IsLocked && IsSame(genres, current.Titles)) return;

        // Before the genres are written, so that the original ones are never lost
        replaced[id] = new ReplacedGenres(original, genres);
        await stateFile.Save(state, ct);
        await write(genres, true);
    }

    private static bool IsSame(IEnumerable<string> a, IEnumerable<string> b)
    {
        return a.Select(g => g.ToNormalized()).ToHashSet().SetEquals(b.Select(g => g.ToNormalized()));
    }
}
