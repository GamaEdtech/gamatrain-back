namespace GamaEdtech.Application.Interface
{
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAnnotation;
    using GamaEdtech.Data.Dto.PastPaper;

    /// <summary>
    /// The past paper files users bought on gama-api, copied into <c>LegacyPastPaperPurchases</c> before gama-api shut down
    /// (the copy itself was removed on 2026-12-01). Each becomes a <c>ContentPurchases</c> row (<c>PastPaper</c>, paid by
    /// <c>GamaApi</c>) once its buyer has an account here, so nobody pays for a file twice. See docs/business/past-papers.md,
    /// "Purchases made on gama-api".
    /// </summary>
    [Injectable]
    public interface IPastPaperPurchaseImportService
    {
        /// <summary>
        /// Turns every copied purchase whose paper and buyer are both here into its ownership row; the rest wait for a
        /// later run. Reads only this backend's database.
        /// </summary>
        Task<ResultData<PastPaperPurchaseImportResultDto>> LinkAsync();
    }
}
