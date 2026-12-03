namespace GamaEdtech.Application.Service
{
    /// <summary>
    /// The match of content on its topics (<c>CurriculumContentTopics</c>), shared by every source that lists content by
    /// topic. Which topics a list brings in (a topic's links to other boards) is the curriculum's (<see cref="CurriculumLinking"/>);
    /// gama-api's own link chain (<c>LegacyTaxonomyRelations</c>) is no longer read since 2026-12-02.
    /// </summary>
    internal static class TopicMatching
    {
        /// <summary>Content of this kind tagged with any of these curriculum topics (<c>CurriculumContentTopics</c>, written on
        /// every save): <c>t => topics.Any(c => c.ContentKind == kind &amp;&amp; c.ContentId == t.Id &amp;&amp; ids.Contains(c.TopicId))</c>.</summary>
        internal static System.Linq.Expressions.Expression<Func<T, bool>> OnTopics<T>(IQueryable<Domain.Entity.Curriculum.CurriculumContentTopic> topics,
            Domain.Enumeration.CurriculumContentKind kind, IReadOnlyCollection<int> ids)
        {
            List<int> wanted = [.. ids];
            System.Linq.Expressions.Expression<Func<long, bool>> template = id => topics.Any(c => c.ContentKind == kind && c.ContentId == id && wanted.Contains(c.TopicId));
            var content = System.Linq.Expressions.Expression.Parameter(typeof(T), "t");
            var body = new Replace(template.Parameters[0], System.Linq.Expressions.Expression.Property(content, "Id")).Visit(template.Body);
            return System.Linq.Expressions.Expression.Lambda<Func<T, bool>>(body, content);
        }

        private sealed class Replace(System.Linq.Expressions.ParameterExpression from, System.Linq.Expressions.Expression to) : System.Linq.Expressions.ExpressionVisitor
        {
            protected override System.Linq.Expressions.Expression VisitParameter(System.Linq.Expressions.ParameterExpression node) => node == from ? to : base.VisitParameter(node);
        }
    }
}
