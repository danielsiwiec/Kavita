using System.Net.Http;
using System.Text;
using System.Text.Json;
using Kavita.Models.Builders;
using Kavita.Models.DTOs.Hardcover;
using Kavita.Models.DTOs.Progress;
using Kavita.Models.Entities;
using Kavita.Models.Entities.Enums;
using Kavita.Models.Entities.User;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit.Abstractions;

namespace Kavita.Services.Tests.Hardcover;

public sealed class HardcoverHighlightTests(ITestOutputHelper outputHelper) : HardcoverSyncTest(outputHelper)
{
    private const string Author = "The Author";
    private const int Everyone = 1;
    private const int OnlyMe = 3;
    private static readonly string[] Catalog = ["Vicious", "Nexus"];

    private sealed record Quote(int Id, int BookId, string Entry, int Privacy = Everyone, string? Day = null, int? EditionId = null, string Metadata = "{}", string Custom = "null");

    /// <summary>
    /// The quotes on Hardcover. It answers and changes like the real one
    /// </summary>
    private readonly List<Quote> _journal = [];
    private int _hardcoverUserId = 1;
    private int? _editionPages = 200;
    private bool _refusesChanges;
    /// <summary>
    /// Changes something, but the answer gets lost
    /// </summary>
    private bool _losesAnswers;
    private bool _hasPermission = true;
    private Action? _onChange;
    private int _nextId = 1000;

    [Fact]
    public async Task AHighlight_BecomesAQuoteOnlyTheUserCanSee()
    {
        await SetupLibrary();
        await Highlight("Vicious", "Plenty of humans were monstrous.", percentage: 0.251f);

        await Sync();

        var quote = Assert.Single(_journal);
        Assert.Equal((BookId("Vicious"), "Plenty of humans were monstrous.", OnlyMe, "2026-11-03", 7), (quote.BookId, quote.Entry, quote.Privacy, quote.Day, quote.EditionId));
        Assert.Equal(("pages", 50, 200, 25.1), Position(quote));
        Assert.Contains("\"event\":\"quote\"", ChangeCalls().Single());
        Assert.Contains("\"tags\":[]", ChangeCalls().Single());
        Assert.Equal((HardcoverShelfResult.Success, 1, 0, 0), await Status());
        Assert.Equal(1, (await GetStatus()).HighlightCount);
    }

    [Fact]
    public async Task HasOnlyThePercentage_WhenNobodyKnowsThePages()
    {
        _editionPages = null;
        await SetupLibrary();
        await Highlight("Vicious", "A quote", percentage: 0.251f);

        await Sync();

        Assert.Equal(("percent", 25, 100, 25.1), Position(_journal.Single()));
    }

    [Fact]
    public async Task HasNoPosition_WhenItIsNotKnown()
    {
        await SetupLibrary();
        await Highlight("Vicious", "A quote");

        await Sync();

        Assert.DoesNotContain("position", _journal.Single().Metadata);
    }

    [Fact]
    public async Task TheNote_GoesBelowTheText()
    {
        await SetupLibrary();
        await Highlight("Vicious", " A quote ", "My note\n");
        await Highlight("Nexus", "Another quote", "  ");

        await Sync();

        Assert.Equal(["A quote\n\nNote: My note", "Another quote"], _journal.Select(q => q.Entry));
    }

    [Fact]
    public async Task AsksHardcoverForNothing_WhenThereIsNothingNew()
    {
        await SetupLibrary();
        await Highlight("Vicious", "A quote");
        await Sync();

        RestartHardcover();
        await CreateService().SyncReading();

        Assert.Empty(Hardcover.CallLog);
        Assert.Equal((HardcoverShelfResult.Success, 1, 0, 0), await Status());
    }

    [Fact]
    public async Task TheHourlyRun_SendsNewHighlights_AlsoOfABookThatWasNeverLookedUp()
    {
        await SetupLibrary();
        await Highlight("Vicious", "A quote");

        await SyncReading();

        Assert.Equal("A quote", _journal.Single().Entry);
    }

    [Fact]
    public async Task ChangingAHighlight_ChangesOnlyTheTextOfTheQuote()
    {
        await SetupLibrary();
        var id = await Highlight("Vicious", "A quote");
        await Sync();
        _journal[0] = _journal[0] with { Privacy = Everyone };

        await Change(id, "A longer quote", "and a note");
        await SyncReading();

        Assert.Equal(("A longer quote\n\nNote: and a note", Everyone), (_journal.Single().Entry, _journal.Single().Privacy));
        Assert.DoesNotContain("privacy", ChangeCalls().Single());
        Assert.Equal((HardcoverShelfResult.Success, 0, 1, 0), await Status());
    }

    [Fact]
    public async Task RemovingAHighlight_RemovesItsQuote()
    {
        await SetupLibrary();
        _journal.Add(new Quote(1, BookId("Vicious"), "Written on Hardcover"));
        var id = await Highlight("Vicious", "A quote");
        await Highlight("Vicious", "Another quote");
        await Sync();

        await Delete(id);
        await SyncReading();

        Assert.Equal(["Written on Hardcover", "Another quote"], _journal.Select(q => q.Entry));
        Assert.Equal((HardcoverShelfResult.Success, 0, 0, 1), await Status());
        Assert.Equal(1, (await GetStatus()).HighlightCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LosingABook_KeepsItsQuotes(bool isHourlyRun)
    {
        await SetupLibrary();
        await Highlight("Vicious", "A quote");
        await Sync();

        Context.ChangeTracker.Clear();
        Context.Series.Remove(await Context.Series.SingleAsync(s => s.Name == "Vicious"));
        await Context.SaveChangesAsync();
        Assert.Empty(Context.AppUserAnnotation);
        await (isHourlyRun ? SyncReading() : Sync());
        await Sync();

        Assert.Single(_journal);
        Assert.Empty(ChangeCalls());
    }

    [Fact]
    public async Task AQuoteTheUserRemovedOnHardcover_StaysRemoved()
    {
        await SetupLibrary();
        var id = await Highlight("Vicious", "A quote");
        await Sync();
        _journal.Clear();

        await Sync();
        await Change(id, "A longer quote", null);
        await Sync();
        await Delete(id);
        await Sync();

        Assert.Empty(_journal);
        Assert.Empty(ChangeCalls());
    }

    [Fact]
    public async Task AQuoteTheUserWroteOnHardcover_IsNeitherRepeatedNorTouched()
    {
        await SetupLibrary();
        _journal.Add(new Quote(1, BookId("Vicious"), "The same  quote"));
        var id = await Highlight("Vicious", "The same quote");

        await Sync();
        Assert.Equal(0, (await GetStatus()).HighlightCount);
        await Change(id, "The same quote", "and a note");
        await Sync();
        await Delete(id);
        await Sync();

        Assert.Equal(new Quote(1, BookId("Vicious"), "The same  quote"), Assert.Single(_journal));
    }

    [Fact]
    public async Task TheSameWordsTwice_AreTwoQuotes()
    {
        await SetupLibrary();
        await Highlight("Vicious", "Who knows");
        await Highlight("Vicious", "Who knows");
        await Highlight("Nexus", "Who knows");

        await Sync();
        FileSystem.File.Delete(StateFile);
        await Sync();

        Assert.Equal(3, _journal.Count);
    }

    [Fact]
    public async Task LosingTheStateFile_RepeatsNothing()
    {
        await SetupLibrary();
        var id = await Highlight("Vicious", "A quote", "with a note");
        await Highlight("Nexus", "Another quote");
        await Sync();

        FileSystem.File.Delete(StateFile);
        await Sync();
        Assert.Equal(2, _journal.Count);
        Assert.Empty(ChangeCalls());

        // It still knows its own
        await Delete(id);
        await Sync();
        Assert.Equal("Another quote", _journal.Single().Entry);
    }

    [Fact]
    public async Task LosingAnAnswer_RepeatsNothing()
    {
        await SetupLibrary();
        await Highlight("Vicious", "A quote");
        _losesAnswers = true;
        await Sync();
        Assert.Single(_journal);
        Assert.Equal((HardcoverShelfResult.Failed, 0, 0, 0), await Status());

        _losesAnswers = false;
        await SyncReading();

        Assert.Single(_journal);
        Assert.Equal((HardcoverShelfResult.Success, 0, 0, 0), await Status());
        Assert.Equal(1, (await GetStatus()).HighlightCount);
    }

    [Fact]
    public async Task TriesAgain_WhenHardcoverRefused()
    {
        await SetupLibrary();
        for (var i = 0; i < 5; i++) await Highlight("Vicious", $"Quote {i}");
        _refusesChanges = true;
        await Sync();
        Assert.Equal(3, ChangeCalls().Count);
        Assert.Equal((HardcoverShelfResult.Failed, 0, 0, 0), await Status());

        _refusesChanges = false;
        await SyncReading();

        Assert.Equal(5, _journal.Count);
        Assert.Equal((HardcoverShelfResult.Success, 5, 0, 0), await Status());
    }

    [Fact]
    public async Task Says_WhenTheKeyMayNotReadTheJournal()
    {
        await SetupLibrary();
        await Highlight("Vicious", "A quote");
        _hasPermission = false;

        await Sync();

        Assert.Empty(_journal);
        Assert.Equal((HardcoverShelfResult.MissingPermission, 0, 0, 0), await Status());
    }

    [Fact]
    public async Task AnotherAccount_GetsAllHighlights()
    {
        await SetupLibrary();
        await Highlight("Vicious", "A quote");
        await Sync();

        _journal.Clear();
        _hardcoverUserId = 2;
        await Highlight("Vicious", "Another quote");
        await SyncReading();
        await SyncReading();

        Assert.Equal(["Another quote", "A quote"], _journal.Select(q => q.Entry));
    }

    [Fact]
    public async Task TurningItOff_KeepsTheQuotes_AndTurningItOnAgainRepeatsNothing()
    {
        await SetupLibrary();
        await Highlight("Vicious", "A quote");
        await Sync();

        await TurnOn(ratings: true);
        await Highlight("Vicious", "Another quote");
        await Sync();
        await SyncReading();
        Assert.Equal("A quote", _journal.Single().Entry);

        await TurnOn(highlights: true);
        await Sync();
        Assert.Equal(["A quote", "Another quote"], _journal.Select(q => q.Entry));
    }

    [Fact]
    public async Task TurningItOffDuringARun_Stops()
    {
        await SetupLibrary();
        for (var i = 0; i < 5; i++) await Highlight("Vicious", $"Quote {i}");
        _onChange = () => TurnOffDirectly();

        await Sync();

        Assert.Single(_journal);
    }

    [Fact]
    public async Task SendsOnlyWhatBelongsThere()
    {
        await SetupLibrary();
        await Highlight("Vicious", "A quote");
        await Highlight("Vicious", "   ");
        await Highlight("Unknown Book", "Not on Hardcover");
        await Highlight("A Comic", "Not a book");
        await Highlight("Hidden Book", "In a library without access");
        var other = new AppUserBuilder("other", "other@example.com", await Context.SiteTheme.FirstAsync()).Build();
        Context.AppUser.Add(other);
        await Context.SaveChangesAsync();
        await Highlight("Vicious", "Of someone else", userId: other.Id);

        await Sync();
        await SyncReading();

        Assert.Equal("A quote", _journal.Single().Entry);
        // Not every hour for a book that is not on Hardcover
        Assert.Empty(Hardcover.CallLog);
    }

    [Fact]
    public async Task AnotherHighlightWithTheSameId_IsNew()
    {
        await SetupLibrary();
        var id = await Highlight("Vicious", "A quote");
        await Sync();

        // A backup of the database was restored
        await Context.AppUserAnnotation.ExecuteDeleteAsync();
        await Highlight("Nexus", "Another quote", id: id);
        await Sync();

        Assert.Equal([(BookId("Vicious"), "A quote"), (BookId("Nexus"), "Another quote")], _journal.Select(q => (q.BookId, q.Entry)));
    }

    private async Task SetupLibrary()
    {
        await SetupLibrary("good-key",
            CreateSeries("Vicious", new LibraryBook("Vicious", Author)),
            CreateSeries("Nexus", new LibraryBook("Nexus", Author)),
            CreateSeries("Unknown Book", new LibraryBook("Unknown Book", Author)));
        await TurnOn(highlights: true);
    }

    private static int BookId(string title) => Array.IndexOf(Catalog, title) + 100;

    private Task Sync()
    {
        SimulateHardcover();
        return CreateService().Sync();
    }

    private Task SyncReading()
    {
        SimulateHardcover();
        return CreateService().SyncReading();
    }

    private void SimulateHardcover()
    {
        RestartHardcover();
        foreach (var title in Catalog)
        {
            RespondWithSearch(title, SearchResult(title, Author, BookId(title)));
        }
        if (_hasPermission)
        {
            Hardcover.ForCallsTo("*").WithRequestBody("*reading_journal*").RespondWith(() => Answer(AnswerJournal));
        }
        else
        {
            Hardcover.ForCallsTo("*").WithRequestBody("*reading_journal*").RespondWith("""{"error":"insufficient_scope","scope":"read:journal"}""", 403);
        }
        // Only the first book is on the shelf
        Hardcover.ForCallsTo("*").WithRequestBody("*user_books*").RespondWith(() => Answer((_, variables) => new
        {
            me = new[] { new { id = _hardcoverUserId, user_books = new[] { new { book_id = BookId("Vicious"), edition_id = 7, edition = new { pages = _editionPages } } } } },
            books = variables.GetProperty("bookIds").EnumerateArray().Select(id => new { id = id.GetInt32(), pages = (int?) null })
        }));
    }

    private StringContent Answer(Func<string, JsonElement, object> answer)
    {
        var call = JsonDocument.Parse(Hardcover.CallLog[^1].RequestBody).RootElement;
        return new StringContent(JsonSerializer.Serialize(new { data = answer(call.GetProperty("query").GetString()!, call.GetProperty("variables")) }), Encoding.UTF8, "application/json");
    }

    private object AnswerJournal(string query, JsonElement variables)
    {
        if (!query.StartsWith("mutation"))
        {
            Assert.Equal(_hardcoverUserId, variables.GetProperty("userId").GetInt32());
            var quotes = _journal.Where(q => q.Id > variables.GetProperty("after").GetInt32()).OrderBy(q => q.Id);
            return new { reading_journals = quotes.Select(q => new { id = q.Id, book_id = q.BookId, entry = q.Entry, metadata = JsonDocument.Parse(q.Metadata).RootElement, custom = JsonDocument.Parse(q.Custom).RootElement }) };
        }

        var name = new[] { "insert_reading_journal", "update_reading_journal", "delete_reading_journal" }.Single(n => query.Contains(n + "("));
        if (_refusesChanges) return new Dictionary<string, object> { [name] = new { id = (int?) null, errors = new[] { "Refused" } } };

        var id = ChangeJournal(name, variables);
        _onChange?.Invoke();
        return _losesAnswers ? new { } : new Dictionary<string, object> { [name] = new { id, errors = (string[]?) null } };
    }

    private int ChangeJournal(string name, JsonElement variables)
    {
        if (name.StartsWith("insert"))
        {
            var quote = variables.GetProperty("quote");
            _journal.Add(new Quote(_nextId++, quote.GetProperty("book_id").GetInt32(), quote.GetProperty("entry").GetString()!, quote.GetProperty("privacy_setting_id").GetInt32(),
                quote.GetProperty("action_at").GetString(), quote.GetProperty("edition_id").Deserialize<int?>(), KeepPosition(quote.GetProperty("metadata")), quote.GetProperty("custom").GetRawText()));
            return _journal[^1].Id;
        }

        var index = _journal.FindIndex(q => q.Id == variables.GetProperty("id").GetInt32());
        var id = _journal[index].Id;
        if (name.StartsWith("delete")) _journal.RemoveAt(index);
        else _journal[index] = _journal[index] with { Entry = variables.GetProperty("quote").GetProperty("entry").GetString()! };

        return id;
    }

    /// <summary>
    /// Hardcover drops everything else from the metadata of a quote
    /// </summary>
    private static string KeepPosition(JsonElement metadata)
    {
        return metadata.TryGetProperty("position", out var position) ? JsonSerializer.Serialize(new { position }) : "{}";
    }

    /// <summary>
    /// What this run changed on Hardcover
    /// </summary>
    private List<string> ChangeCalls() => Hardcover.CallLog.Select(c => c.RequestBody).Where(b => b.Contains("mutation")).ToList();

    private static (string Type, int Value, int Possible, double Percent) Position(Quote quote)
    {
        var position = JsonDocument.Parse(quote.Metadata).RootElement.GetProperty("position");
        return (position.GetProperty("type").GetString()!, position.GetProperty("value").GetInt32(), position.GetProperty("possible").GetInt32(), Math.Round(position.GetProperty("percent").GetDouble(), 1));
    }

    private async Task<(HardcoverShelfResult Result, int Added, int Updated, int Removed)> Status()
    {
        var status = (await GetStatus()).Highlights!;
        return (status.Result, status.AddedCount, status.UpdatedCount, status.RemovedCount);
    }

    private async Task<int> Highlight(string title, string text, string? comment = null, float? percentage = null, int? userId = null, int id = 0)
    {
        Context.ChangeTracker.Clear();
        var chapter = await Context.Chapter.AsNoTracking().Include(c => c.Volume).ThenInclude(v => v.Series).SingleAsync(c => c.TitleName == title);
        if (percentage != null)
        {
            Context.MangaFile.Add(new MangaFile { ChapterId = chapter.Id, FilePath = $"/books/{title}.epub", FileName = title, Format = MangaFormat.Epub, Pages = 10 });
            BookProgress.GetPercentage(Arg.Is<ProgressDto>(p => p.ChapterId == chapter.Id && p.PageNum == 3 && p.BookScrollId == "//body/p[2]"), UserId, Arg.Any<MangaFile>(), Arg.Any<CancellationToken>())
                .Returns(percentage);
        }

        var annotation = new AppUserAnnotation
        {
            Id = id, KoboId = string.Empty, XPath = "//body/p[2]", EndingXPath = "//body/p[2]", SelectedText = text, CommentPlainText = comment, PageNumber = 3, AppUserId = userId ?? UserId,
            ChapterId = chapter.Id, VolumeId = chapter.VolumeId, SeriesId = chapter.Volume.SeriesId, LibraryId = chapter.Volume.Series.LibraryId
        };
        Context.AppUserAnnotation.Add(annotation);
        await Context.SaveChangesAsync();
        await Context.AppUserAnnotation.Where(a => a.Id == annotation.Id).ExecuteUpdateAsync(s => s.SetProperty(a => a.Created, new DateTime(2026, 11, 3, 23, 30, 0)));

        return annotation.Id;
    }

    private Task Change(int id, string text, string? comment)
    {
        return Context.AppUserAnnotation.Where(a => a.Id == id).ExecuteUpdateAsync(s => s.SetProperty(a => a.SelectedText, text).SetProperty(a => a.CommentPlainText, comment));
    }

    private Task Delete(int id) => Context.AppUserAnnotation.Where(a => a.Id == id).ExecuteDeleteAsync();

    private void TurnOffDirectly()
    {
        var settings = Context.ServerSetting.AsNoTracking().Single(s => s.Key == ServerSettingKey.HardcoverSettings).Value.Replace("\"SyncHighlights\":true", "\"SyncHighlights\":false");
        Context.ServerSetting.Where(s => s.Key == ServerSettingKey.HardcoverSettings).ExecuteUpdate(s => s.SetProperty(x => x.Value, settings));
    }
}
