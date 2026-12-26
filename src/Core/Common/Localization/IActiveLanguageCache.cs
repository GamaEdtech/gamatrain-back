namespace GamaEdtech.Common.Localization
{
    using GamaEdtech.Common.DataAnnotation;

    /// <summary>The active language codes, kept in memory: every request needs them (<see cref="RouteValueRequestCultureProvider"/>).</summary>
    [Injectable]
    public interface IActiveLanguageCache
    {
        /// <summary>The codes, from memory while they are fresh, else from <paramref name="load"/>. It never throws because
        /// <paramref name="load"/> failed: it answers the last known codes, or the default language when there are none yet.</summary>
        Task<IReadOnlyList<string?>> GetAsync(Func<Task<IReadOnlyList<string?>>> load);
    }
}
