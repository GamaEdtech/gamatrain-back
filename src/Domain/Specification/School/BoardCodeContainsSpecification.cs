namespace GamaEdtech.Domain.Specification.School
{
    using System.Linq;
    using System.Linq.Expressions;

    using GamaEdtech.Common.DataAccess.Specification;
    using GamaEdtech.Domain.Entity;

    /// <summary>Schools that teach any of these boards, by their lookup ids (the curriculum boards' <c>LegacyId</c>).</summary>
    public sealed class BoardCodeContainsSpecification(IEnumerable<int> codes) : SpecificationBase<School>
    {
        public override Expression<Func<School, bool>> Expression() =>
            (t) => t.SchoolQualifications.Any(q => q.Board != null && q.Board.LegacyId != null && codes.Contains(q.Board.LegacyId.Value));
    }
}
