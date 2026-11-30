namespace GamaEdtech.Application.Service
{
    using System.Linq;

    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Data.Dto.Curriculum;
    using GamaEdtech.Domain.Entity.Curriculum;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.EntityFrameworkCore;

    /// <summary>
    /// Each document type's base price and multiplier, from the curriculum model (Admin › Curriculum › Document types): every
    /// file of a paper is priced by its type, as the files are one list. The question paper is <c>qp</c>, its Word file
    /// <c>qpw</c>, the mark scheme <c>ms</c>, an extra file its own type; those three also keep the paper's own multiplier.
    /// An empty base price uses the file's format's (<c>PastPaperFilePrices</c>); an empty multiplier is 1, or an extra file
    /// type's lookup item's <c>price_multiplier</c>. See docs/business/past-papers.md, "Prices".
    /// </summary>
    internal sealed class PastPaperTypePrices
    {
        private readonly Dictionary<string, (int? Base, decimal? Multiplier)> byCode;
        private readonly Dictionary<int, (int? Base, decimal? Multiplier)> byLegacyId;

        private PastPaperTypePrices(Dictionary<string, (int?, decimal?)> byCode, Dictionary<int, (int?, decimal?)> byLegacyId) =>
            (this.byCode, this.byLegacyId) = (byCode, byLegacyId);

        public static async Task<PastPaperTypePrices> LoadAsync(IUnitOfWork uow)
        {
            var rows = await uow.GetRepository<CurriculumDocumentType, int>().GetManyQueryable()
                .Select(t => new { t.Code, t.LegacyId, t.BasePrice, t.PriceMultiplier }).ToListAsync();
            return new(
                rows.Where(t => CurriculumCopyRules.IsPaperFile(t.Code)).ToDictionary(t => t.Code!, t => (t.BasePrice, t.PriceMultiplier)),
                rows.Where(t => t.LegacyId != null).GroupBy(t => t.LegacyId!.Value).ToDictionary(t => t.Key, t => (t.First().BasePrice, t.First().PriceMultiplier)));
        }

        /// <summary>A file's price: its type's base price (else its format's), its pages (an extra file's length), the
        /// paper's referee score and the multipliers.</summary>
        public int Price(IReadOnlyDictionary<string, int> formatPrices, PastPaperFileKind kind, int? typeId, string? extension, int? pages, int refereeScore,
            decimal paperMultiplier, string? typeMetadata)
        {
            var (basePrice, multiplier) = Type(kind, typeId);
            var factor = Multiplier(kind, multiplier, paperMultiplier, typeMetadata);
            return basePrice is int own
                ? PastPaperPricing.Price(own, extension, pages, refereeScore, factor)
                : PastPaperPricing.Price(formatPrices, extension, pages, refereeScore, factor);
        }

        /// <summary>The pages a file is priced by: a question paper and its Word file the question's, a mark scheme its own, any
        /// other file its gama-api <c>Length</c> when copied with one, else its own pages. A file uploaded here has no
        /// <c>Length</c>, so before 2026-11-30 it was priced at 0 pages and shown free (a new solved paper).</summary>
        public static int? Pages(PastPaperFileKind kind, int? ownPages, int? length, int? questionPages)
        {
            var paperFilePages = kind == PastPaperFileKind.Answer ? ownPages : questionPages;
            return kind == PastPaperFileKind.Extra ? length ?? ownPages : paperFilePages;
        }

        /// <summary>A file's multiplier: a question paper's, Word file's or mark scheme's is the paper's times its type's; an
        /// extra file's its type's, or its lookup item's when the model has none (most extra file types are free there, at 0).</summary>
        public decimal Multiplier(PastPaperFileKind kind, int? typeId, decimal paperMultiplier, string? typeMetadata) =>
            Multiplier(kind, Type(kind, typeId).Multiplier, paperMultiplier, typeMetadata);

        private static decimal Multiplier(PastPaperFileKind kind, decimal? own, decimal paperMultiplier, string? typeMetadata) =>
            kind == PastPaperFileKind.Extra ? own ?? PastPaperPricing.ExtraTypeMultiplier(typeMetadata) : paperMultiplier * (own ?? 1);

        private (int? Base, decimal? Multiplier) Type(PastPaperFileKind kind, int? typeId)
        {
            if (kind == PastPaperFileKind.Extra)
            {
                return typeId is int id && byLegacyId.TryGetValue(id, out var type) ? type : default;
            }

            var code = CurriculumCopyRules.QuestionPaperCode;
            if (kind == PastPaperFileKind.Answer)
            {
                code = CurriculumCopyRules.MarkSchemeCode;
            }
            else if (kind == PastPaperFileKind.QuestionWord)
            {
                code = CurriculumCopyRules.QuestionPaperWordCode;
            }

            return byCode.GetValueOrDefault(code);
        }
    }
}
