using Kavita.API.Database;
using Kavita.API.Services.SignalR;
using Kavita.Common.Helpers;
using Kavita.Database;
using Kavita.Database.Tests;
using Kavita.Models.Builders;
using Kavita.Models.Constants;
using Kavita.Models.DTOs.Dashboard;
using Kavita.Models.DTOs.Filtering.v2;
using Kavita.Models.DTOs.Filtering.v2.FilterFields;
using Kavita.Models.DTOs.Filtering.v2.Requests;
using Kavita.Models.DTOs.Filtering.v2.SortFields;
using Kavita.Models.DTOs.SignalR;
using Kavita.Models.Entities;
using Kavita.Models.Entities.Enums;
using Kavita.Models.Entities.Progress;
using Kavita.Models.Entities.User;
using Kavita.Services.Builders;
using Kavita.Services.Helpers.SmartFilter;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit.Abstractions;

namespace Kavita.Services.Tests;

public class AutoSmartFilterServiceTests(ITestOutputHelper outputHelper) : AbstractDbTest(outputHelper)
{
    private readonly IEventHub _eventHub = Substitute.For<IEventHub>();
    private IUnitOfWork _unitOfWork = null!;
    private DataContext _context = null!;
    private Library _library = null!;
    private int _userId;

    [Fact]
    public async Task IsOffWithTenFiltersAtFirst()
    {
        await Setup();

        Assert.Equal(new AutoSmartFilterDto { IsEnabled = false, Count = 10 }, await CreateService().GetSettings(_userId));
    }

    [Fact]
    public async Task ReplacesAllFilters_WithTheMostPopularGenres()
    {
        await Setup();
        await AddUserFilter("My Favorites");

        await TurnOn(2);

        Assert.Equal(["Fantasy", "Horror"], await Filters());
        Assert.Empty(await _context.AppUserDashboardStream.Where(s => s.SmartFilter != null).ToListAsync());
        Assert.Equal([("Currently Reading", 0)], await SideNav());
        Assert.True(await CreateService().IsEnabled(_userId));
    }

    [Fact]
    public async Task FiltersByTheGenre()
    {
        await Setup();
        await TurnOn(1);

        var filter = Assert.IsType<SeriesFilterV2Dto>(SmartFilterHelper.Decode((await _context.AppUserSmartFilter.SingleAsync(f => f.Name == "Fantasy")).Filter));

        var statement = Assert.Single(filter.Statements);
        Assert.Equal("Fantasy", filter.Name);
        Assert.Equal((SeriesFilterField.Genres, FilterComparison.Contains, $"{await GenreId("Fantasy")}"), (statement.Field, statement.Comparison, statement.Value));
    }

    [Fact]
    public async Task SkipsGenresWithoutSeries()
    {
        await Setup();
        _context.Genre.Add(new GenreBuilder("Unused").Build());
        await _context.SaveChangesAsync();

        await TurnOn(50);

        Assert.Equal(["Fantasy", "Horror", "Travel"], await Filters());
    }

    [Fact]
    public async Task KeepsPinnedFilters_WhileTheirGenreIsPopular()
    {
        await Setup();
        await TurnOn(2);
        await PinToDashboard("Fantasy");
        await PinToDashboard("Horror");
        var fantasyId = await _context.AppUserSmartFilter.Where(f => f.Name == "Fantasy").Select(f => f.Id).SingleAsync();
        await AddSeries("Travel", 3);

        await CreateService().RefreshAll();

        Assert.Equal(["Fantasy", "Travel"], await Filters());
        Assert.Equal([fantasyId], await _context.AppUserDashboardStream.Where(s => s.SmartFilter != null).Select(s => s.SmartFilter!.Id).ToListAsync());
    }

    [Fact]
    public async Task FollowsAGenreThatWasAddedAgain()
    {
        await Setup();
        await TurnOn(1);
        var oldId = await GenreId("Fantasy");
        await _context.Genre.Where(g => g.Title == "Fantasy").ExecuteDeleteAsync();
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();
        _context.Genre.Add(new GenreBuilder("Placeholder").Build());
        await _context.SaveChangesAsync();
        await AddSeries("Fantasy", 5);
        Assert.NotEqual(oldId, await GenreId("Fantasy"));

        await CreateService().RefreshAll();

        var filter = Assert.IsType<SeriesFilterV2Dto>(SmartFilterHelper.Decode((await _context.AppUserSmartFilter.SingleAsync(f => f.Name == "Fantasy")).Filter));
        Assert.Equal($"{await GenreId("Fantasy")}", Assert.Single(filter.Statements).Value);
    }

    [Fact]
    public async Task ChangesTheNumberOfFilters()
    {
        await Setup();
        await TurnOn(3);
        await TurnOn(1);

        Assert.Equal(["Fantasy"], await Filters());
    }

    [Fact]
    public async Task LeavesTheFiltersToTheUser_WhenItIsTurnedOff()
    {
        await Setup();
        await TurnOn(1);
        await CreateService().UpdateSettings(_userId, new AutoSmartFilterDto { IsEnabled = false, Count = 1 });
        await AddUserFilter("My Favorites");

        await CreateService().RefreshAll();

        Assert.False(await CreateService().IsEnabled(_userId));
        Assert.Equal(["Fantasy", "My Favorites"], await Filters());
    }

    [Fact]
    public async Task LeavesOtherUsersAlone()
    {
        await Setup();
        await AddUserFilter("My Favorites");
        var other = new AppUserBuilder("other", "other@example.com", await _context.SiteTheme.FirstAsync()).Build();
        _context.AppUser.Add(other);
        await _context.SaveChangesAsync();

        await CreateService().UpdateSettings(other.Id, new AutoSmartFilterDto { IsEnabled = true });

        Assert.Equal(["My Favorites"], await Filters());
        Assert.False(await CreateService().IsEnabled(_userId));
        // Has access to no library, so there are no genres to choose from
        Assert.Equal(["Currently Reading"], await _context.AppUserSmartFilter.Where(f => f.AppUserId == other.Id).Select(f => f.Name).ToListAsync());
    }

    [Fact]
    public async Task OnlyTellsTheUser_WhenSomethingChanged()
    {
        await Setup();
        await TurnOn(2);
        await _eventHub.Received(1).SendMessageToAsync(MessageFactory.DashboardUpdate, Arg.Any<SignalRMessageDto>(), _userId, Arg.Any<CancellationToken>());
        await _eventHub.Received(1).SendMessageToAsync(MessageFactory.SideNavUpdate, Arg.Any<SignalRMessageDto>(), _userId, Arg.Any<CancellationToken>());
        _eventHub.ClearReceivedCalls();

        await CreateService().RefreshAll();

        Assert.Empty(_eventHub.ReceivedCalls());
    }

    [Fact]
    public async Task PutsTheBestRatedOnTopOfTheHomePage()
    {
        await Setup();
        await PinProvided("on-deck", 0);
        await PinProvided("newly-added", 1);
        await RateASeries(4.5f);

        await TurnOn(2);

        Assert.Equal(["Best Rated", "Fantasy", "Horror"], (await Filters()).Order());
        Assert.Equal([("Best Rated", 0), ("on-deck", 1), ("newly-added", 2)], await HomePage());

        var filter = Assert.IsType<SeriesFilterV2Dto>(SmartFilterHelper.Decode((await _context.AppUserSmartFilter.SingleAsync(f => f.Name == "Best Rated")).Filter));
        Assert.Equal((SeriesSortField.UserRating, false), (filter.SortOptions!.SortField, filter.SortOptions.IsAscending));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LeavesTheHomePageToTheUserAfterwards(bool isRemoved)
    {
        await Setup();
        await PinProvided("on-deck", 0);
        await RateASeries(4.5f);
        await TurnOn(2);
        if (isRemoved) await _context.AppUserDashboardStream.Where(s => s.Name == "Best Rated").ExecuteDeleteAsync();
        else await _context.AppUserDashboardStream.Where(s => s.Name == "Best Rated").ExecuteUpdateAsync(s => s.SetProperty(x => x.Order, 7));

        await CreateService().RefreshAll();

        Assert.Equal(isRemoved ? [("on-deck", 1)] : [("on-deck", 1), ("Best Rated", 7)], await HomePage());
    }

    [Fact]
    public async Task HasNoBestRated_UntilSomethingIsRated()
    {
        await Setup();
        await TurnOn(1);
        Assert.Equal(["Fantasy"], await Filters());

        await RateASeries(3);
        await CreateService().RefreshAll();

        Assert.Equal(["Best Rated", "Fantasy"], (await Filters()).Order());
    }

    [Fact]
    public async Task PutsWhatIsCurrentlyReadOnTopOfTheSideNav()
    {
        await Setup();
        await PinToSideNav("want-to-read", 1);
        await PinToSideNav("books", 2);
        await Read("Finished", 10);
        await Read("Started first", 1);
        await Read("Started last", 9);

        await TurnOn(1);

        Assert.Equal([("Currently Reading", 0), ("want-to-read", 2), ("books", 3)], await SideNav());

        var filter = Assert.IsType<SeriesFilterV2Dto>(SmartFilterHelper.Decode((await _context.AppUserSmartFilter.SingleAsync(f => f.Name == "Currently Reading")).Filter));
        var series = await _unitOfWork.SeriesRepository.GetSeriesDtoForLibraryIdAsync(_userId, UserParams.Infinite, filter);
        Assert.Equal(["Started last", "Started first"], series.Select(s => s.Name));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LeavesTheSideNavToTheUserAfterwards(bool isRemoved)
    {
        await Setup();
        await PinToSideNav("books", 1);
        await TurnOn(1);
        if (isRemoved) await _context.AppUserSideNavStream.Where(s => s.Name == "Currently Reading").ExecuteDeleteAsync();
        else await _context.AppUserSideNavStream.Where(s => s.Name == "Currently Reading").ExecuteUpdateAsync(s => s.SetProperty(x => x.Order, 7));

        await CreateService().RefreshAll();

        Assert.Equal(isRemoved ? [("books", 2)] : [("books", 2), ("Currently Reading", 7)], await SideNav());
    }

    private async Task<List<(string, int)>> SideNav()
    {
        var streams = await _context.AppUserSideNavStream.AsNoTracking().Where(s => s.AppUserId == _userId).OrderBy(s => s.Order).ToListAsync();
        return streams.Select(s => (s.Name, s.Order)).ToList();
    }

    private async Task PinToSideNav(string name, int order)
    {
        _context.AppUserSideNavStream.Add(new AppUserSideNavStream { Name = name, Order = order, IsProvided = true, StreamType = SideNavStreamType.WantToRead, Visible = true, AppUserId = _userId });
        await _context.SaveChangesAsync();
    }

    private async Task Read(string name, int pagesRead)
    {
        _context.ChangeTracker.Clear();
        var chapter = new ChapterBuilder("1").WithPages(10).Build();
        var volume = new VolumeBuilder("1").WithChapter(chapter).Build();
        var series = new SeriesBuilder(name).WithVolume(volume).Build();
        series.LibraryId = _library.Id;
        _context.Series.Add(series);
        await _context.SaveChangesAsync();
        _context.AppUserProgresses.Add(new AppUserProgress { AppUserId = _userId, LibraryId = _library.Id, SeriesId = series.Id, VolumeId = volume.Id, ChapterId = chapter.Id, PagesRead = pagesRead });
        await _context.SaveChangesAsync();
    }

    private async Task<List<(string, int)>> HomePage()
    {
        var streams = await _context.AppUserDashboardStream.AsNoTracking().Where(s => s.AppUserId == _userId).OrderBy(s => s.Order).ToListAsync();
        return streams.Select(s => (s.Name, s.Order)).ToList();
    }

    private async Task PinProvided(string name, int order)
    {
        _context.AppUserDashboardStream.Add(new AppUserDashboardStream { Name = name, Order = order, IsProvided = true, StreamType = DashboardStreamType.OnDeck, Visible = true, AppUserId = _userId });
        await _context.SaveChangesAsync();
    }

    private async Task RateASeries(float rating)
    {
        _context.AppUserRating.Add(new AppUserRating { AppUserId = _userId, SeriesId = await _context.Series.Select(s => s.Id).FirstAsync(), Rating = rating, HasBeenRated = true });
        await _context.SaveChangesAsync();
    }

    private Task TurnOn(int count) => CreateService().UpdateSettings(_userId, new AutoSmartFilterDto { IsEnabled = true, Count = count });

    // All but the one that is always there
    private Task<List<string>> Filters() => _context.AppUserSmartFilter.Where(f => f.AppUserId == _userId && f.Name != "Currently Reading").OrderBy(f => f.Id).Select(f => f.Name).ToListAsync();

    private Task<int> GenreId(string title) => _context.Genre.Where(g => g.Title == title).Select(g => g.Id).SingleAsync();

    private async Task AddUserFilter(string name)
    {
        _context.ChangeTracker.Clear();
        var filter = new AppUserSmartFilter { Name = name, Filter = SmartFilterHelper.Encode(new SeriesFilterV2Dto { Name = name }), EntityType = FilterEntityType.Series, AppUserId = _userId };
        _context.AppUserSmartFilter.Add(filter);
        await _context.SaveChangesAsync();
        await PinToDashboard(name);
        _context.AppUserSideNavStream.Add(new AppUserSideNavStream { Name = name, Order = 9, IsProvided = false, StreamType = SideNavStreamType.SmartFilter, Visible = true, SmartFilter = filter, AppUserId = _userId });
        await _context.SaveChangesAsync();
    }

    private async Task PinToDashboard(string name)
    {
        var filter = await _context.AppUserSmartFilter.SingleAsync(f => f.Name == name);
        _context.AppUserDashboardStream.Add(new AppUserDashboardStream { Name = name, Order = 9, IsProvided = false, StreamType = DashboardStreamType.SmartFilter, Visible = true, SmartFilter = filter, AppUserId = _userId });
        await _context.SaveChangesAsync();
    }

    private AutoSmartFilterService CreateService()
    {
        _context.ChangeTracker.Clear();
        return new AutoSmartFilterService(_unitOfWork, _eventHub);
    }

    private async Task Setup()
    {
        (_unitOfWork, _context, _) = await CreateDatabase();

        _library = new LibraryBuilder("Books", LibraryType.Book).Build();
        var user = new AppUserBuilder("admin", "admin@example.com").WithRole(PolicyConstants.AdminRole).WithLibrary(_library).Build();
        _context.AppUser.Add(user);
        await _context.SaveChangesAsync();
        _userId = user.Id;

        await AddSeries("Travel", 1);
        await AddSeries("Fantasy", 3);
        await AddSeries("Horror", 2);
    }

    private async Task AddSeries(string genre, int count)
    {
        _context.ChangeTracker.Clear();
        var entity = await _context.Genre.FirstOrDefaultAsync(g => g.Title == genre) ?? new GenreBuilder(genre).Build();
        for (var i = 0; i < count; i++)
        {
            var series = new SeriesBuilder($"{genre} {Guid.NewGuid()}").Build();
            series.LibraryId = _library.Id;
            series.Metadata.Genres = [entity];
            _context.Series.Add(series);
        }
        await _context.SaveChangesAsync();
    }
}
