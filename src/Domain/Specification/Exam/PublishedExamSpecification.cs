namespace GamaEdtech.Domain.Specification.Exam
{
    using System.Linq.Expressions;

    using GamaEdtech.Common.DataAccess.Specification;
    using GamaEdtech.Domain.Entity;

    public sealed class PublishedExamSpecification : SpecificationBase<Exam>
    {
        private static readonly byte[] PublishedStatuses = [1, 5, 7];

        /// <summary>The exam statuses the public can see and take: the single source for every public exam read.</summary>
        public static IReadOnlyList<byte> Statuses => PublishedStatuses;

        public override Expression<Func<Exam, bool>> Expression() => (t) => !t.IsDeleted && PublishedStatuses.Contains(t.Status);
    }
}
