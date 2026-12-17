namespace GamaEdtech.Application.Interface
{
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAnnotation;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Domain.Enumeration;

    [Injectable]
    public interface IXpService
    {
        /// <summary>
        /// Adds XP (or takes some back, never below 0) to the user's week and lifetime total, and seats them in a weekly group
        /// with their first XP of the week. Runs on the caller's <paramref name="uow"/> so it is part of the caller's
        /// transaction; call it after the caller's own save. See docs/business/leaderboard.md.
        /// </summary>
        Task<ResultData<bool>> AddAsync(IUnitOfWork uow, long userId, XpSource source, int amount, DateTimeOffset now);
    }
}
