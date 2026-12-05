using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace GreenHedges.HomeServer.Common.Web.Data;

public static class ConcurrencyExtensions
{
    /// <summary>
    /// Saves an edit only if the row hasn't changed since the form was loaded, i.e. its
    /// <see cref="AuditedEntity.RowVersion"/> still matches <paramref name="loadedRowVersion"/>.
    /// </summary>
    /// <returns>
    /// False if someone else changed or deleted the row in the meantime. Nothing is saved, and
    /// <paramref name="entity"/> is reloaded with the latest values (or detached if it was deleted). The conflict is
    /// logged as a warning (the type and key; the values may be personal).
    /// </returns>
    public static async Task<bool> TrySaveEditAsync<T>(this DbContext db, T entity, byte[] loadedRowVersion)
        where T : AuditedEntity
    {
        db.Entry(entity).Property(e => e.RowVersion).OriginalValue = loadedRowVersion;
        try
        {
            await db.SaveChangesAsync();
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            var key = string.Join(",", db.Entry(entity).Metadata.FindPrimaryKey()!.Properties
                .Select(p => db.Entry(entity).Property(p.Name).CurrentValue));
            await db.Entry(entity).ReloadAsync();
            db.GetService<ILoggerFactory>().CreateLogger(typeof(ConcurrencyExtensions).FullName!).LogWarning(
                "Edit conflict: {Entity} {Key} was {Change} by someone else since it was loaded, so the edit wasn't saved",
                typeof(T).Name, key, db.Entry(entity).State == EntityState.Detached ? "deleted" : "changed");
            return false;
        }
    }
}
