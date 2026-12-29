using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Kavita.API.Database;
using Kavita.Models.Entities.User;
using Microsoft.EntityFrameworkCore;

namespace Kavita.Services.BookSync;

/// <summary>
/// Want to Read in Kavita, which lists series
/// </summary>
public sealed class WantToReadList(IUnitOfWork unitOfWork)
{
    public Task<HashSet<int>> GetSeriesIds(int userId, CancellationToken ct = default)
    {
        return unitOfWork.DataContext.AppUser
            .Where(u => u.Id == userId)
            .SelectMany(u => u.WantToRead)
            .Select(w => w.SeriesId)
            .ToHashSetAsync(ct);
    }

    /// <param name="userId"></param>
    /// <param name="plan"></param>
    /// <param name="saveShared">Saves what both sides have in common now. Happens together with the change, so the two never disagree</param>
    /// <param name="ct"></param>
    internal async Task Change(int userId, WantToReadPlan plan, Func<Task> saveShared, CancellationToken ct = default)
    {
        if (plan.SeriesToAdd.Count > 0 || plan.SeriesToRemove.Count > 0)
        {
            // Another user loaded earlier would still have the old list
            unitOfWork.DataContext.ChangeTracker.Clear();
            var user = await unitOfWork.DataContext.AppUser.Include(u => u.WantToRead).SingleAsync(u => u.Id == userId, ct);
            user.WantToRead = user.WantToRead
                .Where(w => !plan.SeriesToRemove.Contains(w.SeriesId))
                .Concat(plan.SeriesToAdd.Select(id => new AppUserWantToRead { SeriesId = id }))
                .ToList();
        }

        await saveShared();
        if (unitOfWork.HasChanges()) await unitOfWork.CommitAsync(ct);
    }
}
