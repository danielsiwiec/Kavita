using System;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Flurl.Http;
using Kavita.API.Database;
using Kavita.API.Services;
using Kavita.Models.DTOs.Hardcover;
using Kavita.Models.Entities.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Kavita.Services.Hardcover;

public class HardcoverService(IUnitOfWork unitOfWork, HardcoverClient client, ILogger<HardcoverService> logger) : IHardcoverService
{
    private const string BearerPrefix = "Bearer ";
    /// <summary>
    /// Needs the read:catalog permission, unlike asking for the user, which a key for the catalog may not do
    /// </summary>
    private const string CatalogSearch = """query { search(query: "The Hobbit", query_type: "Book", per_page: 1, page: 1) { results } }""";

    public async Task<HardcoverSettingsDto> GetSettings(CancellationToken ct = default)
    {
        // The repository returns the tracked setting, so a running job would never see a change
        var setting = await unitOfWork.DataContext.ServerSetting
            .Where(s => s.Key == ServerSettingKey.HardcoverSettings)
            .Select(s => s.Value)
            .SingleAsync(ct);

        return JsonSerializer.Deserialize<HardcoverSettingsDto>(setting)!;
    }

    public async Task UpdateSyncSettings(HardcoverSyncSettingsDto dto, CancellationToken ct = default)
    {
        await Save(await GetSettings(ct) with { SyncRatings = dto.SyncRatings, SyncGenres = dto.SyncGenres, SyncWantToRead = dto.SyncWantToRead, SyncProgress = dto.SyncProgress, SyncHighlights = dto.SyncHighlights }, ct);
    }

    public async Task<HardcoverKeyDto> GetKey(CancellationToken ct = default)
    {
        return ToDto(await LoadKey(ct), HardcoverKeyStatus.Saved);
    }

    public async Task<HardcoverKeyDto> UpdateKey(string apiKey, CancellationToken ct = default)
    {
        var key = Clean(apiKey);
        if (key.Length > 0)
        {
            var status = await AskHardcover(key, ct);
            if (status != HardcoverKeyStatus.Accepted)
            {
                return new HardcoverKeyDto((await LoadKey(ct)).Length > 0, status);
            }
        }

        await Save(await GetSettings(ct) with { ApiKey = key }, ct);

        return ToDto(key, HardcoverKeyStatus.Accepted);
    }

    public async Task<HardcoverKeyDto> CheckKey(CancellationToken ct = default)
    {
        var key = await LoadKey(ct);

        return ToDto(key, key.Length > 0 ? await AskHardcover(key, ct) : HardcoverKeyStatus.Missing);
    }

    private static HardcoverKeyDto ToDto(string key, HardcoverKeyStatus statusWithKey)
    {
        return key.Length > 0 ? new HardcoverKeyDto(true, statusWithKey) : new HardcoverKeyDto(false, HardcoverKeyStatus.Missing);
    }

    /// <summary>
    /// Hardcover used to show keys as the whole header, and copying a long one can add line breaks
    /// </summary>
    private static string Clean(string apiKey)
    {
        var key = apiKey.Trim();
        if (key.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase)) key = key[BearerPrefix.Length..];

        return string.Concat(key.Where(c => !char.IsWhiteSpace(c)));
    }

    private async Task<string> LoadKey(CancellationToken ct) => (await GetSettings(ct)).ApiKey;

    private Task Save(HardcoverSettingsDto settings, CancellationToken ct)
    {
        return unitOfWork.SettingsRepository.UpdateSettingAsync(ServerSettingKey.HardcoverSettings, JsonSerializer.Serialize(settings), ct);
    }

    private async Task<HardcoverKeyStatus> AskHardcover(string key, CancellationToken ct)
    {
        // Anything else can't be sent as a header
        if (!key.All(c => c is > ' ' and <= '~')) return HardcoverKeyStatus.Rejected;

        try
        {
            var data = await client.Query(key, CatalogSearch, ct: ct);
            if (data.TryGetProperty("search", out var search) && search.ValueKind == JsonValueKind.Object) return HardcoverKeyStatus.Accepted;

            logger.LogWarning("Hardcover answered the check of the API key without a search result");
            return HardcoverKeyStatus.Unreachable;
        }
        catch (Exception ex) when (HardcoverClient.IsFailure(ex))
        {
            logger.LogWarning("Hardcover did not accept the check of the API key: {Message}", ex.Message);
            return await GetFailure(ex);
        }
    }

    private static async Task<HardcoverKeyStatus> GetFailure(Exception ex)
    {
        if (ex is FlurlHttpException { StatusCode: 401 }) return HardcoverKeyStatus.Rejected;

        return await HardcoverClient.IsMissingPermission(ex) ? HardcoverKeyStatus.MissingPermission : HardcoverKeyStatus.Unreachable;
    }
}
