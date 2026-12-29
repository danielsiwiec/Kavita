using System;
using System.Threading;
using System.Threading.Tasks;
using Kavita.API.Services;
using Kavita.Models.DTOs.Goodreads;
using Kavita.Services.BookSync;
using Microsoft.Extensions.Logging;

namespace Kavita.Services.Goodreads;

public class GoodreadsService(BookSyncSettings settings, GoodreadsShelfReader shelfReader, ILogger<GoodreadsService> logger) : IGoodreadsService
{
    public async Task<GoodreadsProfileDto> GetProfile(CancellationToken ct = default)
    {
        return ToDto((await settings.GetGoodreads(ct)).UserId, GoodreadsProfileStatus.Saved);
    }

    public async Task<GoodreadsProfileDto> UpdateProfile(string profile, CancellationToken ct = default)
    {
        var userId = 0;
        if (!string.IsNullOrWhiteSpace(profile))
        {
            var parsed = GoodreadsUserId.Parse(profile);
            var status = parsed == null ? GoodreadsProfileStatus.Invalid : await AskGoodreads(parsed.Value, ct);
            if (status != GoodreadsProfileStatus.Accepted) return new GoodreadsProfileDto((await settings.GetGoodreads(ct)).UserId, status);

            userId = parsed!.Value;
        }

        await settings.Save(await settings.GetGoodreads(ct) with { UserId = userId }, ct);

        return ToDto(userId, GoodreadsProfileStatus.Accepted);
    }

    public async Task UpdateSyncSettings(GoodreadsSyncSettingsDto dto, CancellationToken ct = default)
    {
        await settings.Save(await settings.GetGoodreads(ct) with
        {
            SyncRatings = dto.SyncRatings,
            SyncGenres = dto.SyncGenres,
            SyncWantToRead = dto.SyncWantToRead,
            SyncProgress = dto.SyncProgress
        }, ct);
    }

    private static GoodreadsProfileDto ToDto(int userId, GoodreadsProfileStatus status)
    {
        return new GoodreadsProfileDto(userId, userId > 0 ? status : GoodreadsProfileStatus.Missing);
    }

    private async Task<GoodreadsProfileStatus> AskGoodreads(int userId, CancellationToken ct)
    {
        try
        {
            return await shelfReader.IsPublic(userId, ct) ? GoodreadsProfileStatus.Accepted : GoodreadsProfileStatus.NotPublic;
        }
        catch (Exception ex) when (GoodreadsClient.IsFailure(ex))
        {
            logger.LogWarning("Could not check the Goodreads profile: {Message}", ex.Message);
            return GoodreadsProfileStatus.Unreachable;
        }
    }
}
