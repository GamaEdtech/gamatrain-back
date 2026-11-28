namespace GamaEdtech.Application.Service
{
    using System.Linq;

    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Data.Dto.Curriculum;
    using GamaEdtech.Domain.Entity.Curriculum;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.EntityFrameworkCore;

    /// <summary>
    /// The price multiplier of each document type, from the curriculum model (Admin › Curriculum › Document types): every
    /// file of a paper is priced by its type's, as the files are one list (question and Word files are the question paper,
    /// <c>qp</c>; the answer the mark scheme, <c>ms</c>; an extra file its own type). Empty is 1. A question paper or mark
    /// scheme also keeps the paper's own multiplier. An extra file whose type has no multiplier in the model uses its
    /// lookup item's <c>price_multiplier</c>, as before. See docs/business/past-papers.md, "Prices".
    /// </summary>
    internal sealed record PastPaperTypePrices(decimal? Question, decimal? Answer, IReadOnlyDictionary<int, decimal?> Extra)
    {
        public static async Task<PastPaperTypePrices> LoadAsync(IUnitOfWork uow)
        {
            var rows = await uow.GetRepository<CurriculumDocumentType, int>().GetManyQueryable()
                .Select(t => new { t.Code, t.LegacyId, t.PriceMultiplier }).ToListAsync();
            return new(
                rows.Find(t => t.Code == CurriculumCopyRules.QuestionPaperCode)?.PriceMultiplier,
                rows.Find(t => t.Code == CurriculumCopyRules.MarkSchemeCode)?.PriceMultiplier,
                rows.Where(t => t.LegacyId != null).GroupBy(t => t.LegacyId!.Value).ToDictionary(t => t.Key, t => t.First().PriceMultiplier));
        }

        /// <summary>A file's multiplier: a question paper's or mark scheme's is the paper's times its type's, an extra file's
        /// its type's (the lookup item's metadata when the type isn't in the model).</summary>
        public decimal Multiplier(PastPaperFileKind kind, int? typeId, decimal paperMultiplier, string? typeMetadata)
        {
            if (kind != PastPaperFileKind.Extra)
            {
                var own = kind == PastPaperFileKind.Answer ? Answer : Question;
                return paperMultiplier * (own ?? 1);
            }

            // An empty multiplier falls back to the old lookup item's, so a type the copy hasn't filled keeps its price (most
            // extra file types are free there, at 0).
            return (typeId is int id && Extra.TryGetValue(id, out var type) ? type : null) ?? PastPaperPricing.ExtraTypeMultiplier(typeMetadata);
        }
    }
}
