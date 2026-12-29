using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Kavita.API.Database;
using Kavita.Models.DTOs.Goodreads;
using Kavita.Models.DTOs.Hardcover;
using Kavita.Models.Entities.Enums;
using Microsoft.EntityFrameworkCore;

namespace Kavita.Services.BookSync;

/// <summary>
/// The settings of the syncs with Hardcover and Goodreads. A book has one rating and one set of genres, so only one of them can fill
/// these, and turning that on in one turns it off in the other
/// </summary>
public sealed class BookSyncSettings(IUnitOfWork unitOfWork)
{
    /// <remarks>Includes the API key</remarks>
    public Task<HardcoverSettingsDto> GetHardcover(CancellationToken ct = default) => Load<HardcoverSettingsDto>(ServerSettingKey.HardcoverSettings, ct);

    public Task<GoodreadsSettingsDto> GetGoodreads(CancellationToken ct = default) => Load<GoodreadsSettingsDto>(ServerSettingKey.GoodreadsSettings, ct);

    public async Task Save(HardcoverSettingsDto settings, CancellationToken ct = default)
    {
        var goodreads = await GetGoodreads(ct);
        await Save(ServerSettingKey.HardcoverSettings, settings, ct);

        var rest = goodreads with { SyncRatings = goodreads.SyncRatings && !settings.SyncRatings, SyncGenres = goodreads.SyncGenres && !settings.SyncGenres };
        if (rest != goodreads) await Save(ServerSettingKey.GoodreadsSettings, rest, ct);
    }

    public async Task Save(GoodreadsSettingsDto settings, CancellationToken ct = default)
    {
        var hardcover = await GetHardcover(ct);
        await Save(ServerSettingKey.GoodreadsSettings, settings, ct);

        var rest = hardcover with { SyncRatings = hardcover.SyncRatings && !settings.SyncRatings, SyncGenres = hardcover.SyncGenres && !settings.SyncGenres };
        if (rest != hardcover) await Save(ServerSettingKey.HardcoverSettings, rest, ct);
    }

    private async Task<T> Load<T>(ServerSettingKey key, CancellationToken ct)
    {
        // The repository returns the tracked setting, so a running job would never see a change
        var setting = await unitOfWork.DataContext.ServerSetting
            .Where(s => s.Key == key)
            .Select(s => s.Value)
            .SingleAsync(ct);

        return JsonSerializer.Deserialize<T>(setting)!;
    }

    private Task Save<T>(ServerSettingKey key, T value, CancellationToken ct)
    {
        return unitOfWork.SettingsRepository.UpdateSettingAsync(key, JsonSerializer.Serialize(value), ct);
    }
}
