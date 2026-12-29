using System.IO.Abstractions.TestingHelpers;
using System.Text.Json;
using Flurl.Http.Testing;
using Kavita.API.Database;
using Kavita.API.Services.Reading;
using Kavita.API.Services.SignalR;
using Kavita.Common.Extensions;
using Kavita.Database;
using Kavita.Database.Repositories;
using Kavita.Database.Tests;
using Kavita.Models.Builders;
using Kavita.Models.Constants;
using Kavita.Models.DTOs.Hardcover;
using Kavita.Models.Entities;
using Kavita.Models.Entities.Enums;
using Kavita.Services.Builders;
using Kavita.Services.BookSync;
using Kavita.Services.Hardcover;
using Kavita.Services.Tests.BookSync;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit.Abstractions;

namespace Kavita.Services.Tests.Hardcover;

/// <summary>
/// Runs the whole sync against a small library and answers written by the test
/// </summary>
public abstract class HardcoverSyncTest(ITestOutputHelper outputHelper) : BookSyncTest(outputHelper), IDisposable
{
    private const string EmptyAnswer = """{"data":{"books":[],"book_mappings":[],"editions":[],"search":{"results":{"hits":[]}}}}""";

    protected HttpTest Hardcover { get; private set; } = CreateEmptyHardcover();
    protected static string StateFile => ConfigDirectory + HardcoverStateFile.FileName;

    public void Dispose() => Hardcover.Dispose();

    protected static object Book(string title, int id = 1, double rating = 0, int ratings = 100, params (string Tag, int Count)[] genres)
    {
        return new
        {
            id, title, rating, slug = GetSlug(title), users_count = 10, ratings_count = ratings,
            cached_tags = new { Genre = genres.Select(g => new { tag = g.Tag, count = g.Count }) }
        };
    }

    protected static object SearchResult(string title, string author, int id = 1, double rating = 0, int ratings = 100, params string[] genres)
    {
        return new { document = new { id = $"{id}", title, rating, slug = GetSlug(title), users_count = 10, ratings_count = ratings, author_names = new[] { author }, genres } };
    }

    protected static string GetSlug(string title) => title.ToLowerInvariant().Replace(' ', '-').Replace("'", string.Empty);

    protected void Respond(string query, object data, string variables = "")
    {
        Hardcover.ForCallsTo("*").WithRequestBody($"*{query}*{variables}*").RespondWith(JsonSerializer.Serialize(new { data }));
    }

    protected void RespondWithSearch(string text, params object[] hits) => Respond("search(", new { search = new { results = new { hits } } }, $"\"text\":\"{text.Replace("'", "\\u0027")}");

    /// <summary>
    /// Forgets the calls and the books. Has no effect on a test that calls it in another async method
    /// </summary>
    protected void RestartHardcover()
    {
        Hardcover.Dispose();
        Hardcover = CreateEmptyHardcover();
    }

    private static HttpTest CreateEmptyHardcover()
    {
        var hardcover = new HttpTest();
        hardcover.RespondWith(EmptyAnswer);
        return hardcover;
    }

    protected void AgeLookups()
    {
        FileSystem.File.WriteAllText(StateFile, FileSystem.File.ReadAllText(StateFile).Replace($"\"CheckedUtc\": \"{DateTime.UtcNow.Year}", "\"CheckedUtc\": \"2020"));
    }

    protected async Task<HardcoverSyncDto> GetStatus()
    {
        var status = await CreateService().GetStatus();
        Assert.False(status.IsRunning);
        return status;
    }

    protected Task TurnOn(bool ratings = false, bool genres = false, bool wantToRead = false, bool progress = false, bool highlights = false)
    {
        return CreateSettings().UpdateSyncSettings(new HardcoverSyncSettingsDto(ratings, genres, wantToRead, progress, highlights));
    }

    protected HardcoverSyncService CreateService()
    {
        Context.ChangeTracker.Clear();
        var client = new HardcoverClient { MinInterval = TimeSpan.Zero };
        var shelf = new HardcoverShelf(client);

        return new HardcoverSyncService(UnitOfWork, CreateSettings(), Repository, new HardcoverBookFinder(client), new RatingWriter(Repository), new GenreWriter(Repository),
            new HardcoverWantToReadSync(UnitOfWork, shelf, new WantToReadList(UnitOfWork), Substitute.For<ILogger<HardcoverWantToReadSync>>()),
            new HardcoverProgressSync(ProgressReader, shelf, HardcoverState, Substitute.For<ILogger<HardcoverProgressSync>>()),
            new HardcoverHighlightSync(UnitOfWork, Repository, BookProgress, CreateSettings(), new HardcoverJournal(client), HardcoverState, Substitute.For<ILogger<HardcoverHighlightSync>>()),
            CreateAutoSmartFilters(), HardcoverState, GoodreadsState, Substitute.For<ILogger<HardcoverSyncService>>());
    }

    private HardcoverService CreateSettings()
    {
        return new HardcoverService(CreateSettingsStore(), new HardcoverClient { MinInterval = TimeSpan.Zero }, Substitute.For<ILogger<HardcoverService>>());
    }

    protected async Task SetupLibrary(string apiKey, params Series[] series)
    {
        await SetupLibrary(series);
        await SaveKey(apiKey);
    }

    protected async Task SaveKey(string apiKey)
    {
        Context.ChangeTracker.Clear();
        await UnitOfWork.SettingsRepository.UpdateSettingAsync(ServerSettingKey.HardcoverSettings, JsonSerializer.Serialize(await CreateSettings().GetSettings() with { ApiKey = apiKey }));
    }
}
