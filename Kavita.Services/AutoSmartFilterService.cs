using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Kavita.API.Database;
using Kavita.API.Repositories;
using Kavita.API.Services;
using Kavita.API.Services.SignalR;
using Kavita.Common.Helpers;
using Kavita.Models.DTOs.Dashboard;
using Kavita.Models.DTOs.Filtering.v2;
using Kavita.Models.DTOs.Filtering.v2.FilterFields;
using Kavita.Models.DTOs.Filtering.v2.Requests;
using Kavita.Models.DTOs.Filtering.v2.SortFields;
using Kavita.Models.DTOs.Filtering.v2.SortOptions;
using Kavita.Models.DTOs.Metadata;
using Kavita.Models.DTOs.SignalR;
using Kavita.Models.Entities;
using Kavita.Models.Entities.Enums;
using Kavita.Models.Entities.User;
using Kavita.Services.Helpers.SmartFilter;
using Microsoft.EntityFrameworkCore;

namespace Kavita.Services;

public class AutoSmartFilterService(IUnitOfWork unitOfWork, IEventHub eventHub) : IAutoSmartFilterService
{
    private const string BestRated = "Best Rated";
    private const string CurrentlyReading = "Currently Reading";
    private static readonly SemaphoreSlim UpdateLock = new(1, 1);

    public async Task<AutoSmartFilterDto> GetSettings(int userId, CancellationToken ct = default)
    {
        return (await LoadSettings(ct)).Users.GetValueOrDefault(userId) ?? new AutoSmartFilterDto();
    }

    public async Task<bool> IsEnabled(int userId, CancellationToken ct = default) => (await GetSettings(userId, ct)).IsEnabled;

    public async Task UpdateSettings(int userId, AutoSmartFilterDto settings, CancellationToken ct = default)
    {
        await UpdateLock.WaitAsync(ct);
        try
        {
            var all = await LoadSettings(ct);
            all.Users[userId] = settings;
            await unitOfWork.SettingsRepository.UpdateSettingAsync(ServerSettingKey.AutoSmartFilterSettings, JsonSerializer.Serialize(all), ct);

            if (settings.IsEnabled) await Refresh(userId, settings.Count, ct);
        }
        finally
        {
            UpdateLock.Release();
        }
    }

    public async Task RefreshAll(CancellationToken ct = default)
    {
        await UpdateLock.WaitAsync(ct);
        try
        {
            foreach (var (userId, settings) in (await LoadSettings(ct)).Users.Where(u => u.Value.IsEnabled))
            {
                await Refresh(userId, settings.Count, ct);
            }
        }
        finally
        {
            UpdateLock.Release();
        }
    }

    /// <summary>
    /// Keeps the filters of genres that are still popular, as the user may have added them to the home page or side nav
    /// </summary>
    private async Task Refresh(int userId, int count, CancellationToken ct)
    {
        var user = await unitOfWork.UserRepository.GetUserByIdAsync(userId, AppUserIncludes.SmartFilters | AppUserIncludes.DashboardStreams | AppUserIncludes.SideNavStreams, ct);
        if (user == null) return;

        var wanted = (await unitOfWork.GenreRepository.GetBrowseableGenre(userId, UserParams.Infinite, ct))
            .Where(g => g.SeriesCount > 0)
            .OrderByDescending(g => g.SeriesCount)
            .ThenBy(g => g.Title)
            .Take(count)
            .Select(CreateGenreFilter)
            .ToList();
        if (await unitOfWork.DataContext.AppUserRating.AnyAsync(r => r.AppUserId == userId && r.Rating > 0, ct)) wanted.Add(CreateBestRatedFilter());
        wanted.Add(CreateCurrentlyReadingFilter());

        foreach (var filter in user.SmartFilters.Where(f => !wanted.Exists(w => IsSame(w, f))).ToList())
        {
            await Delete(filter, ct);
        }

        foreach (var filter in wanted)
        {
            var existing = user.SmartFilters.FirstOrDefault(f => IsSame(filter, f));
            if (existing != null)
            {
                existing.Filter = filter.Filter;
                continue;
            }

            user.SmartFilters.Add(filter);
            if (filter.Name == BestRated) AddToTopOfHomePage(user, filter);
            if (filter.Name == CurrentlyReading) AddToTopOfSideNav(user, filter);
        }

        if (!unitOfWork.HasChanges()) return;
        await unitOfWork.CommitAsync(ct);

        await eventHub.SendMessageToAsync(MessageFactory.DashboardUpdate, MessageFactory.DashboardUpdateEvent(userId), userId, ct);
        await eventHub.SendMessageToAsync(MessageFactory.SideNavUpdate, MessageFactory.SideNavUpdateEvent(userId), userId, ct);
    }

    private async Task Delete(AppUserSmartFilter filter, CancellationToken ct)
    {
        unitOfWork.UserRepository.Delete(await unitOfWork.UserRepository.GetDashboardStreamWithFilter(filter.Id, ct));
        unitOfWork.UserRepository.Delete(await unitOfWork.UserRepository.GetSideNavStreamWithFilter(filter.Id, ct));
        unitOfWork.AppUserSmartFilterRepository.Delete(filter);
    }

    /// <summary>
    /// Only for a new filter, as the user may move or remove it afterwards
    /// </summary>
    private static void AddToTopOfHomePage(AppUser user, AppUserSmartFilter filter)
    {
        foreach (var stream in user.DashboardStreams) stream.Order++;

        user.DashboardStreams.Add(new AppUserDashboardStream
        {
            Name = filter.Name,
            IsProvided = false,
            StreamType = DashboardStreamType.SmartFilter,
            Visible = true,
            Order = 0,
            SmartFilter = filter
        });
    }

    /// <inheritdoc cref="AddToTopOfHomePage"/>
    private static void AddToTopOfSideNav(AppUser user, AppUserSmartFilter filter)
    {
        foreach (var stream in user.SideNavStreams) stream.Order++;

        user.SideNavStreams.Add(new AppUserSideNavStream
        {
            Name = filter.Name,
            IsProvided = false,
            StreamType = SideNavStreamType.SmartFilter,
            Visible = true,
            Order = 0,
            SmartFilter = filter
        });
    }

    private static bool IsSame(AppUserSmartFilter a, AppUserSmartFilter b) => a.Name == b.Name && a.EntityType == b.EntityType;

    private static AppUserSmartFilter CreateGenreFilter(GenreTagDto genre)
    {
        return CreateFilter(genre.Title, SeriesSortField.CreatedDate, (SeriesFilterField.Genres, FilterComparison.Contains, $"{genre.Id}"));
    }

    private static AppUserSmartFilter CreateBestRatedFilter()
    {
        return CreateFilter(BestRated, SeriesSortField.UserRating, (SeriesFilterField.UserRating, FilterComparison.GreaterThan, "0"));
    }

    /// <summary>
    /// The same series as behind the title of On Deck, the last read first
    /// </summary>
    private static AppUserSmartFilter CreateCurrentlyReadingFilter()
    {
        return CreateFilter(CurrentlyReading, SeriesSortField.ReadProgress,
            (SeriesFilterField.ReadProgress, FilterComparison.GreaterThan, "0"),
            (SeriesFilterField.ReadProgress, FilterComparison.NotEqual, "100"));
    }

    private static AppUserSmartFilter CreateFilter(string name, SeriesSortField sortField, params (SeriesFilterField Field, FilterComparison Comparison, string Value)[] statements)
    {
        var filter = new SeriesFilterV2Dto
        {
            Name = name,
            Statements = statements.Select(s => new SeriesFilterStatementDto { Field = s.Field, Comparison = s.Comparison, Value = s.Value }).ToList(),
            SortOptions = new SeriesSortOptionDto { SortField = sortField, IsAscending = false }
        };

        return new AppUserSmartFilter { Name = name, Filter = SmartFilterHelper.Encode(filter), EntityType = filter.EntityType };
    }

    private async Task<AutoSmartFilterSettingsDto> LoadSettings(CancellationToken ct)
    {
        // The repository returns the tracked setting, which may be outdated in a background job
        var setting = await unitOfWork.DataContext.ServerSetting
            .Where(s => s.Key == ServerSettingKey.AutoSmartFilterSettings)
            .Select(s => s.Value)
            .SingleAsync(ct);

        return JsonSerializer.Deserialize<AutoSmartFilterSettingsDto>(setting)!;
    }
}
