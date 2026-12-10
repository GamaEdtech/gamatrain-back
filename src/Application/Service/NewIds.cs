namespace GamaEdtech.Application.Service
{
    using System.Linq;

    using GamaEdtech.Common.DataAccess.Entities;
    using GamaEdtech.Common.DataAccess.UnitOfWork;

    using Microsoft.EntityFrameworkCore;
    using Microsoft.Extensions.Logging;

    /// <summary>
    /// New rows of the tables copied from gama-api (questions, exams, attempts, tutorials, papers, topic matches) take the next id
    /// after the highest one: gama-api's ids are kept, and pages, purchases and results depend on them, so the tables don't
    /// generate ids. Two adds at once can pick the same id; the loser's save fails on the key and tries the next one.
    /// </summary>
    internal static class NewIds
    {
        /// <summary>How many ids an add tries before it gives up.</summary>
        internal const int SaveAttempts = 3;

        /// <summary>The id after the highest one in the table (1 when it is empty).</summary>
        internal static async Task<long> NextAsync<T>(IUnitOfWork uow)
            where T : class, IEntity<T, long> =>
            (await uow.GetRepository<T>().GetManyQueryable(t => true).MaxAsync(t => (long?)t.Id) ?? 0) + 1;

        /// <summary>Saves a new row under the next id, in its own unit of work, trying again if another add took the id
        /// meanwhile. <paramref name="prepare"/> runs after the id is set and before the save (e.g. to number the row's
        /// children).</summary>
        internal static async Task<long> SaveAsync<T>(IUnitOfWorkProvider provider, ILogger logger, T row, Func<IUnitOfWork, T, Task>? prepare = null)
            where T : class, IEntity<T, long>
        {
            var attempt = 1;
            while (true)
            {
                var uow = provider.CreateUnitOfWork();
                row.Id = await NextAsync<T>(uow);
                if (prepare is not null)
                {
                    await prepare(uow, row);
                }

                uow.GetRepository<T>().Add(row);
                try
                {
                    _ = await uow.SaveChangesAsync();
                    return row.Id;
                }
                catch (DbUpdateException exc) when (attempt < SaveAttempts)
                {
                    logger.LogWarning(exc, "{Type} id {Id} was taken meanwhile; trying the next one", typeof(T).Name, row.Id);
                    attempt++;
                }
            }
        }
    }
}
