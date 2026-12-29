using Kavita.Models.DTOs.Goodreads;
using Kavita.Models.DTOs.Hardcover;
using Kavita.Services.Goodreads;
using Kavita.Services.Tests.BookSync;
using Flurl.Http.Testing;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit.Abstractions;

namespace Kavita.Services.Tests.Goodreads;

public sealed class GoodreadsServiceTests(ITestOutputHelper outputHelper) : BookSyncTest(outputHelper), IDisposable
{
    private readonly HttpTest _httpTest = new();

    public void Dispose() => _httpTest.Dispose();

    [Fact]
    public async Task HasNoProfileAtFirst()
    {
        await SetupLibrary();

        Assert.Equal(new GoodreadsProfileDto(0, GoodreadsProfileStatus.Missing), await CreateService().GetProfile());
        _httpTest.ShouldNotHaveMadeACall();
    }

    [Fact]
    public async Task SavesAPublicProfile()
    {
        await SetupLibrary();
        _httpTest.RespondWith(GoodreadsWidget.Script([]));

        var updated = await CreateService().UpdateProfile("https://www.goodreads.com/user/show/12345678-some-reader");

        Assert.Equal(new GoodreadsProfileDto(12345678, GoodreadsProfileStatus.Accepted), updated);
        Assert.Equal(new GoodreadsProfileDto(12345678, GoodreadsProfileStatus.Saved), await CreateService().GetProfile());
        _httpTest.ShouldHaveCalled("https://www.goodreads.com/review/custom_widget/12345678*").Times(1);
    }

    [Theory]
    [InlineData("some-reader", GoodreadsProfileStatus.Invalid)]
    [InlineData("1", GoodreadsProfileStatus.NotPublic)]
    [InlineData("2", GoodreadsProfileStatus.Unreachable)]
    [InlineData("3", GoodreadsProfileStatus.Unreachable)]
    public async Task KeepsTheOldProfile_WhenTheNewOneIsNoUse(string profile, GoodreadsProfileStatus expected)
    {
        await SetupLibrary();
        await CreateSettingsStore().Save(new GoodreadsSettingsDto { UserId = 12345678 });
        _httpTest.ForCallsTo("*/1.kavita*").RespondWith(GoodreadsWidget.NoShelf);
        _httpTest.ForCallsTo("*/2.kavita*").RespondWith(string.Empty, 202);
        _httpTest.ForCallsTo("*/3.kavita*").RespondWith("down", 503);

        Assert.Equal(new GoodreadsProfileDto(12345678, expected), await CreateService().UpdateProfile(profile));
        Assert.Equal(12345678, (await CreateService().GetProfile()).UserId);
    }

    [Fact]
    public async Task RemovesTheProfile()
    {
        await SetupLibrary();
        await CreateSettingsStore().Save(new GoodreadsSettingsDto { UserId = 12345678, SyncWantToRead = true });

        Assert.Equal(new GoodreadsProfileDto(0, GoodreadsProfileStatus.Missing), await CreateService().UpdateProfile(" "));
        Assert.Equal(new GoodreadsSettingsDto { SyncWantToRead = true }, await CreateSettingsStore().GetGoodreads());
    }

    [Fact]
    public async Task RatingsAndGenres_ComeFromOneServiceAtATime()
    {
        await SetupLibrary();
        await CreateSettingsStore().Save(new HardcoverSettingsDto { ApiKey = "key", SyncRatings = true, SyncGenres = true, SyncWantToRead = true, SyncProgress = true });

        await CreateService().UpdateSyncSettings(new GoodreadsSyncSettingsDto(true, false, true, true));

        Assert.Equal(new HardcoverSettingsDto { ApiKey = "key", SyncRatings = false, SyncGenres = true, SyncWantToRead = true, SyncProgress = true }, await CreateSettingsStore().GetHardcover());

        await CreateSettingsStore().Save(new HardcoverSettingsDto { ApiKey = "key", SyncRatings = true });

        Assert.Equal(new GoodreadsSettingsDto { SyncWantToRead = true, SyncProgress = true }, await CreateSettingsStore().GetGoodreads());
    }

    private GoodreadsService CreateService()
    {
        return new GoodreadsService(CreateSettingsStore(), new GoodreadsShelfReader(new GoodreadsClient { MinInterval = TimeSpan.Zero }), Substitute.For<ILogger<GoodreadsService>>());
    }
}
