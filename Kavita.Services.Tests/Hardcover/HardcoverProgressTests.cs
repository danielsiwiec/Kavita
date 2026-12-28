using System.Net.Http;
using System.Text;
using System.Text.Json;
using Kavita.Models.DTOs.Hardcover;
using Kavita.Models.DTOs.Progress;
using Kavita.Models.Entities.Progress;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit.Abstractions;

namespace Kavita.Services.Tests.Hardcover;

public sealed class HardcoverProgressTests(ITestOutputHelper outputHelper) : HardcoverSyncTest(outputHelper)
{
    private const int WantToRead = 1;
    private const int Reading = 2;
    private const int Read = 3;
    private const int Paused = 4;
    private const int GivenUp = 5;

    private sealed record Entry(int Id, int BookId, int Status, params ShelfRead[] Reads);

    private sealed record ShelfRead(int Id, string? Started = null, string? Finished = null, double Progress = 0, int? Pages = null, int? EditionId = 7);

    private static readonly string[] Catalog = ["Vicious", "The Institute", "Nexus", "Leviathan Wakes", "Caliban's War"];
    private const string Author = "The Author";
    private static readonly DateTime Started = new(2026, 11, 3, 21, 0, 0);
    private static readonly DateTime Finished = new(2026, 11, 20, 23, 30, 0);

    /// <summary>
    /// The shelf on Hardcover. It answers and changes like the real one
    /// </summary>
    private readonly List<Entry> _shelf = [];
    private readonly List<string> _refused = [];
    private int _hardcoverUserId = 1;
    private int? _editionPages = 200;
    /// <summary>
    /// Whether changing the status adds and finishes reads, dated today
    /// </summary>
    private bool _changesReadsByItself;
    private bool _isEmpty;
    private int _nextId = 1000;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABookInProgress_BecomesCurrentlyReading(bool changesReadsByItself)
    {
        _changesReadsByItself = changesReadsByItself;
        await SetupLibrary();
        _shelf.Add(new Entry(1, BookId("Vicious"), WantToRead));
        await ReadInKavita("Vicious", 3);
        await ReadInKavita("Nexus", 5);

        await Sync();

        Assert.Equal((Reading, "2026-11-03", null, 30, 60), Last("Vicious"));
        Assert.Equal((Reading, "2026-11-03", null, 50, 100), Last("Nexus"));
        Assert.All(_shelf, e => Assert.Single(e.Reads));
        Assert.Equal((HardcoverShelfResult.Success, 2, 0, 0), await Status());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFinishedBook_BecomesRead(bool changesReadsByItself)
    {
        _changesReadsByItself = changesReadsByItself;
        await SetupLibrary();
        _shelf.Add(new Entry(1, BookId("Vicious"), Reading, new ShelfRead(11, "2026-10-01", Progress: 20)));
        await FinishInKavita("Vicious");
        await FinishInKavita("Nexus");

        await Sync();

        // It was started somewhere else before
        Assert.Equal((Read, "2026-10-01", "2026-11-20", 100, 200), Last("Vicious"));
        Assert.Equal((Read, "2026-11-03", "2026-11-20", 100, 200), Last("Nexus"));
        Assert.All(_shelf, e => Assert.Single(e.Reads));
        Assert.Equal((HardcoverShelfResult.Success, 0, 0, 2), await Status());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABookThatWasOnlyMarkedAsRead_GetsNoFinishDate(bool changesReadsByItself)
    {
        _changesReadsByItself = changesReadsByItself;
        await SetupLibrary();
        _shelf.Add(new Entry(1, BookId("Nexus"), Reading, new ShelfRead(11, "2026-10-01", Progress: 20)));
        _shelf.Add(new Entry(2, BookId("The Institute"), WantToRead, new ShelfRead(21, "2020-01-01", "2020-02-01", 100)));
        foreach (var title in new[] { "Vicious", "Nexus", "The Institute" })
        {
            await ReadInKavita(title, 10);
            await AddSession(title, 10, isGenerated: true);
        }

        await Sync();

        Assert.Equal(3, _shelf.Count);
        Assert.All(_shelf, e => Assert.Equal(Read, e.Status));
        Assert.DoesNotContain(_shelf.SelectMany(e => e.Reads), r => r.Id != 21 && r.Finished != null);
        Assert.Equal("2026-10-01", Assert.Single(_shelf[0].Reads).Started);
        Assert.Equal(new ShelfRead(21, "2020-01-01", "2020-02-01", 100), _shelf[1].Reads[0]);
    }

    [Fact]
    public async Task UsesThePercentageKavitaShows()
    {
        await SetupLibrary();
        await ReadInKavita("Vicious", 3);
        var chapter = await Chapter("Vicious");
        BookProgress.GetInProgress(UserId, Arg.Any<CancellationToken>()).Returns([
            new BookProgressDto { SeriesId = 1, VolumeId = 1, ChapterId = chapter.Id, PagesRead = 3, Pages = 10, Percentage = 0.0512f }
        ]);

        await Sync();

        Assert.Equal((Reading, "2026-11-03", null, 5.1, 10), Last("Vicious"));
    }

    [Fact]
    public async Task SendsOnlyThePercentage_WhenNobodyKnowsThePages()
    {
        _editionPages = null;
        await SetupLibrary();
        await ReadInKavita("Vicious", 3);

        await Sync();

        Assert.Equal((Reading, "2026-11-03", null, 30, null), Last("Vicious"));
    }

    [Fact]
    public async Task UpdatesTheProgress_WhenTheUserReadsOn()
    {
        await SetupLibrary();
        await ReadInKavita("Vicious", 3);
        await Sync();

        await ReadInKavita("Vicious", 6);
        await SyncProgress();

        Assert.Equal((Reading, "2026-11-03", null, 60, 120), Last("Vicious"));
        Assert.Equal((HardcoverShelfResult.Success, 0, 1, 0), await Status());
    }

    [Fact]
    public async Task AsksHardcoverForNothing_WhenThereIsNoNewProgress()
    {
        await SetupLibrary();
        await ReadInKavita("Vicious", 3);
        await Sync();

        RestartHardcover();
        await CreateService().SyncProgress();

        Assert.Empty(Hardcover.CallLog);
        Assert.Equal((HardcoverShelfResult.Success, 1, 0, 0), await Status());
    }

    [Fact]
    public async Task NeverGoesBack()
    {
        await SetupLibrary();
        _shelf.Add(new Entry(1, BookId("Vicious"), Reading, new ShelfRead(11, "2026-10-01", Progress: 55)));
        await ReadInKavita("Vicious", 3);

        await Sync();
        Assert.Equal(0, ChangeCount());
        await ReadInKavita("Vicious", 2);
        await Sync();

        Assert.Equal(0, ChangeCount());
        Assert.Equal((Reading, "2026-10-01", null, 55, null), Last("Vicious"));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(10)]
    public async Task LeavesABookThatWasReadAlone(int page)
    {
        await SetupLibrary();
        _shelf.Add(new Entry(1, BookId("Vicious"), Read, new ShelfRead(11, "2020-01-01", "2020-02-01", 100)));
        await ReadInKavita("Vicious", page);

        await Sync();
        await ReadInKavita("Vicious", 4);
        await Sync();

        Assert.Equal(0, ChangeCount());
    }

    [Theory]
    [InlineData(Paused)]
    [InlineData(GivenUp)]
    public async Task ReadsOn_OnlyWhenTheUserDoes(int status)
    {
        await SetupLibrary();
        _shelf.Add(new Entry(1, BookId("Vicious"), status, new ShelfRead(11, "2026-10-01", Progress: 10)));
        await ReadInKavita("Vicious", 3);

        await Sync();
        Assert.Equal(0, ChangeCount());

        await ReadInKavita("Vicious", 4);
        await Sync();
        Assert.Equal((Reading, "2026-10-01", null, 40, 80), Last("Vicious"));
    }

    [Fact]
    public async Task ReadingABookAgain_KeepsTheFirstTime()
    {
        await SetupLibrary();
        _shelf.Add(new Entry(1, BookId("Vicious"), WantToRead, new ShelfRead(11, "2020-01-01", "2020-02-01", 100)));
        await ReadInKavita("Vicious", 3);

        await Sync();

        Assert.Equal(2, _shelf[0].Reads.Length);
        Assert.Equal(new ShelfRead(11, "2020-01-01", "2020-02-01", 100), _shelf[0].Reads[0]);
        Assert.Equal((Reading, "2026-11-03", null, 30, 60), Last("Vicious"));
    }

    [Fact]
    public async Task DoesNotUndoWhatTheUserChangesOnHardcover()
    {
        await SetupLibrary();
        await ReadInKavita("Vicious", 3);
        await ReadInKavita("Nexus", 3);
        await Sync();

        _shelf.RemoveAll(e => e.BookId == BookId("Vicious"));
        _shelf[0] = _shelf[0] with { Status = WantToRead };
        await Sync();

        Assert.Equal((BookId("Nexus"), WantToRead), Assert.Single(_shelf.Select(e => (e.BookId, e.Status))));
        Assert.Equal(0, ChangeCount());
    }

    [Fact]
    public async Task IgnoresHavingALook()
    {
        await SetupLibrary();
        await Context.Chapter.Where(c => c.TitleName == "Vicious").ExecuteUpdateAsync(s => s.SetProperty(c => c.Pages, 500));
        await ReadInKavita("Vicious", 2);
        await ReadInKavita("A Comic", 5);
        await ReadInKavita("Hidden Book", 5);

        await Sync();

        Assert.Empty(_shelf);
    }

    [Fact]
    public async Task ABookIsOnlyFinished_WhenItsLastPageWasRead()
    {
        await SetupLibrary();
        await Context.Chapter.Where(c => c.TitleName == "Vicious").ExecuteUpdateAsync(s => s.SetProperty(c => c.Pages, 5000));
        await ReadInKavita("Vicious", 4999);

        await Sync();

        Assert.Equal((Reading, "2026-11-03", null, 99.9, 200), Last("Vicious"));
    }

    [Fact]
    public async Task FindsADuplicateOnHardcoverByItsTitle()
    {
        await SetupLibrary();
        _shelf.Add(new Entry(1, 77, Read));
        _shelf.Add(new Entry(2, 78, Reading));
        await ReadInKavita("Vicious", 3);

        await Sync();

        Assert.Equal(0, ChangeCount());
        Assert.Equal(2, _shelf.Count);
    }

    [Fact]
    public async Task ABookFromToday_IsLookedUpRightAway()
    {
        await SetupLibrary();
        await ReadInKavita("Vicious", 3);

        await SyncProgress();

        Assert.Equal(BookId("Vicious"), Assert.Single(_shelf).BookId);
        Assert.Equal(1, (await GetStatus()).CheckedCount);
    }

    [Fact]
    public async Task AStartedBook_LeavesWantToRead()
    {
        await SetupLibrary();
        await TurnOn(wantToRead: true, progress: true);
        _shelf.Add(new Entry(1, BookId("Vicious"), WantToRead));
        _shelf.Add(new Entry(2, BookId("Nexus"), WantToRead));
        await Sync();
        Assert.Equal(["Nexus", "Vicious"], await ListInKavita());

        await ReadInKavita("Vicious", 3);
        await SyncProgress();
        await Sync();

        Assert.Equal(["Nexus"], await ListInKavita());
        Assert.Equal((Reading, "2026-11-03", null, 30, 60), Last("Vicious"));
        Assert.Equal(2, _shelf.Count);
    }

    [Theory]
    [InlineData("update_user_book_read(")]
    [InlineData("insert_user_book_read(")]
    [InlineData("update_user_book(")]
    [InlineData("insert_user_book(")]
    public async Task TriesAgain_WhenHardcoverRefusesAChange(string refused)
    {
        await SetupLibrary();
        _shelf.Add(new Entry(1, BookId("Vicious"), Reading, new ShelfRead(11, Progress: 10)));
        _shelf.Add(new Entry(2, BookId("The Institute"), WantToRead));
        await ReadInKavita("Vicious", 3);
        await ReadInKavita("The Institute", 3);
        await ReadInKavita("Nexus", 3);
        _refused.Add(refused);

        await Sync();
        Assert.Equal(HardcoverShelfResult.Failed, (await Status()).Result);

        _refused.Clear();
        await SyncProgress();

        Assert.Equal(HardcoverShelfResult.Success, (await Status()).Result);
        Assert.Equal((Reading, null, null, 30, 60), Last("Vicious"));
        Assert.Equal((Reading, "2026-11-03", null, 30, 60), Last("The Institute"));
        Assert.Equal((Reading, "2026-11-03", null, 30, 60), Last("Nexus"));
        Assert.All(_shelf, e => Assert.Single(e.Reads));
    }

    [Fact]
    public async Task ChangesNothing_WhenHardcoverShowsNoBooks()
    {
        await SetupLibrary();
        _shelf.Add(new Entry(1, BookId("Vicious"), Read));
        await ReadInKavita("Vicious", 3);
        await Sync();

        _isEmpty = true;
        await ReadInKavita("Vicious", 4);
        await Sync();

        Assert.Equal(HardcoverShelfResult.EmptyLibrary, (await Status()).Result);
        Assert.Equal(0, ChangeCount());
    }

    [Fact]
    public async Task StartsOver_WithAnotherAccount()
    {
        await SetupLibrary();
        await ReadInKavita("Vicious", 3);
        await Sync();

        _hardcoverUserId = 2;
        _shelf.Clear();
        await ReadInKavita("Vicious", 4);
        await Sync();

        Assert.Equal((Reading, "2026-11-03", null, 40, 80), Last("Vicious"));
    }

    [Fact]
    public async Task DoesNothing_WhenItIsTurnedOff()
    {
        await SetupLibrary();
        await TurnOn(ratings: true);
        await ReadInKavita("Vicious", 3);

        await Sync();
        Assert.Empty(_shelf);
        await SyncProgress();

        Assert.Empty(Hardcover.CallLog);
        Assert.Null((await GetStatus()).Progress);
    }

    private async Task SetupLibrary()
    {
        await SetupLibrary("good-key",
            CreateSeries("Vicious", new LibraryBook("Vicious", Author)),
            CreateSeries("The Institute", new LibraryBook("The Institute", Author)),
            CreateSeries("Nexus", new LibraryBook("Nexus", Author)),
            CreateSeries("The Expanse", new LibraryBook("Leviathan Wakes", Author), new LibraryBook("Caliban's War", Author)));
        await TurnOn(progress: true);
    }

    private static int BookId(string title) => Array.IndexOf(Catalog, title) + 100;

    private Task Sync()
    {
        SimulateHardcover();
        return CreateService().Sync();
    }

    private Task SyncProgress()
    {
        SimulateHardcover();
        return CreateService().SyncProgress();
    }

    private void SimulateHardcover()
    {
        RestartHardcover();
        foreach (var title in Catalog)
        {
            RespondWithSearch(title, SearchResult(title, Author, BookId(title)));
        }
        Hardcover.ForCallsTo("*").WithRequestBody("*user_book*").RespondWith(() =>
        {
            var call = JsonDocument.Parse(Hardcover.CallLog[^1].RequestBody).RootElement;
            return new StringContent(JsonSerializer.Serialize(new { data = Answer(call.GetProperty("query").GetString()!, call.GetProperty("variables")) }), Encoding.UTF8, "application/json");
        });
    }

    private object Answer(string query, JsonElement variables)
    {
        var name = new[] { "insert_user_book_read(", "update_user_book_read(", "insert_user_book(", "update_user_book(" }.FirstOrDefault(query.Contains);
        if (name != null)
        {
            var id = _refused.Contains(name) ? (int?) null : ChangeShelf(name, variables);
            return new Dictionary<string, object> { [name.TrimEnd('(')] = new { id, error = id == null ? "Refused" : null } };
        }

        var entries = _shelf.AsEnumerable();
        if (_isEmpty) entries = [];
        else if (variables.TryGetProperty("after", out var after)) entries = entries.Where(e => e.Id > after.GetInt32()).OrderBy(e => e.Id);
        else entries = entries.Where(e => e.Id == variables.GetProperty("id").GetInt32());

        return new { me = new[] { new { id = _hardcoverUserId, user_books = entries.Select(ToAnswer) } } };
    }

    private object ToAnswer(Entry entry)
    {
        return new
        {
            id = entry.Id, book_id = entry.BookId, status_id = entry.Status, edition_id = 7, edition = new { pages = _editionPages },
            // Anything unknown is a duplicate of the first book
            book = new { title = entry.BookId >= 100 ? Catalog[entry.BookId - 100] : Catalog[0], pages = (int?) null, cached_contributors = new[] { new { contribution = (string?) null, author = new { name = Author } } } },
            user_book_reads = entry.Reads.Select(r => new { id = r.Id, started_at = r.Started, finished_at = r.Finished, progress = r.Progress, edition_id = r.EditionId, edition = new { pages = _editionPages } })
        };
    }

    private int ChangeShelf(string name, JsonElement variables)
    {
        switch (name)
        {
            case "insert_user_book(":
                _shelf.Add(WithStatus(new Entry(_nextId++, variables.GetProperty("bookId").GetInt32(), 0), variables.GetProperty("status").GetInt32()));
                return _shelf[^1].Id;
            case "update_user_book(":
                var index = _shelf.FindIndex(e => e.Id == variables.GetProperty("id").GetInt32());
                _shelf[index] = WithStatus(_shelf[index], variables.GetProperty("status").GetInt32());
                return _shelf[index].Id;
            case "insert_user_book_read(":
                var read = ToRead(_nextId++, variables.GetProperty("read"));
                index = _shelf.FindIndex(e => e.Id == variables.GetProperty("id").GetInt32());
                _shelf[index] = _shelf[index] with { Reads = [.. _shelf[index].Reads, read] };
                return read.Id;
            default:
                read = ToRead(variables.GetProperty("id").GetInt32(), variables.GetProperty("read"));
                index = _shelf.FindIndex(e => e.Reads.Any(r => r.Id == read.Id));
                _shelf[index] = _shelf[index] with { Reads = _shelf[index].Reads.Select(r => r.Id == read.Id ? read : r).ToArray() };
                return read.Id;
        }
    }

    private Entry WithStatus(Entry entry, int status)
    {
        entry = entry with { Status = status };
        if (!_changesReadsByItself) return entry;

        var isOpen = entry.Reads.Any(r => r.Finished == null);
        if (!isOpen) return entry with { Reads = [.. entry.Reads, new ShelfRead(_nextId++, "2026-12-28", status == Read ? "2026-12-28" : null)] };

        return status == Read ? entry with { Reads = entry.Reads.Select(r => r with { Finished = r.Finished ?? "2026-12-28", Progress = 100 }).ToArray() } : entry;
    }

    private static ShelfRead ToRead(int id, JsonElement read)
    {
        return new ShelfRead(id, read.GetProperty("started_at").GetString(), read.GetProperty("finished_at").GetString(), Math.Round(read.GetProperty("progress").GetDouble(), 3),
            read.GetProperty("progress_pages").ValueKind == JsonValueKind.Null ? null : read.GetProperty("progress_pages").GetInt32(), read.GetProperty("edition_id").GetInt32());
    }

    /// <summary>
    /// How often this run changed something on Hardcover
    /// </summary>
    private int ChangeCount() => Hardcover.CallLog.Count(c => c.RequestBody.Contains("mutation"));

    private (int Status, string? Started, string? Finished, double Progress, int? Pages) Last(string title)
    {
        var entry = _shelf.Single(e => e.BookId == BookId(title));
        var read = entry.Reads[^1];
        return (entry.Status, read.Started, read.Finished, read.Progress, read.Pages);
    }

    private async Task<(HardcoverShelfResult Result, int Started, int Updated, int Finished)> Status()
    {
        var status = (await GetStatus()).Progress!;
        return (status.Result, status.StartedCount, status.UpdatedCount, status.FinishedCount);
    }

    private Task<List<string>> ListInKavita()
    {
        return Context.AppUser.Where(u => u.Id == UserId).SelectMany(u => u.WantToRead).Select(w => w.Series.Name).OrderBy(n => n).ToListAsync();
    }

    private Task<Kavita.Models.Entities.Chapter> Chapter(string title)
    {
        return Context.Chapter.AsNoTracking().Include(c => c.Volume).ThenInclude(v => v.Series).SingleAsync(c => c.TitleName == title);
    }

    private async Task ReadInKavita(string title, int page)
    {
        Context.ChangeTracker.Clear();
        var chapter = await Chapter(title);
        var updated = await Context.AppUserProgresses.Where(p => p.ChapterId == chapter.Id).ExecuteUpdateAsync(s => s.SetProperty(p => p.PagesRead, page));
        if (updated > 0) return;

        Context.AppUserProgresses.Add(new AppUserProgress
        {
            AppUserId = UserId, ChapterId = chapter.Id, VolumeId = chapter.VolumeId, SeriesId = chapter.Volume.SeriesId,
            LibraryId = chapter.Volume.Series.LibraryId, PagesRead = page
        });
        await Context.SaveChangesAsync();
        await Context.AppUserProgresses.Where(p => p.ChapterId == chapter.Id).ExecuteUpdateAsync(s => s.SetProperty(p => p.Created, Started));
    }

    private async Task FinishInKavita(string title)
    {
        await ReadInKavita(title, 10);
        await AddSession(title, 10);
    }

    private async Task AddSession(string title, int page, bool isGenerated = false)
    {
        Context.ChangeTracker.Clear();
        var chapter = await Chapter(title);
        Context.AppUserReadingSession.Add(new AppUserReadingSession
        {
            AppUserId = UserId, StartTime = Finished.AddHours(-1), EndTime = Finished, IsActive = false, IsGenerated = isGenerated,
            ActivityData =
            [
                new AppUserReadingSessionActivityData
                {
                    ChapterId = chapter.Id, VolumeId = chapter.VolumeId, SeriesId = chapter.Volume.SeriesId, LibraryId = chapter.Volume.Series.LibraryId,
                    EndPage = page, StartTime = Finished.AddHours(-1), EndTime = Finished
                }
            ]
        });
        await Context.SaveChangesAsync();
    }
}
