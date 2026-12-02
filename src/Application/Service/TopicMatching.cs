namespace GamaEdtech.Application.Service
{
    /// <summary>
    /// The match on a content's "+"-joined topic field (<c>CoreTopicIds</c>), shared by every source that lists content by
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

        // gama-api's topic match on its "+"-joined topic field: the topic alone, first, middle or last.
        internal static System.Linq.Expressions.Expression<Func<T, bool>> TopicIn<T>(string topicField, IReadOnlyCollection<string> keys)
        {
            var paper = System.Linq.Expressions.Expression.Parameter(typeof(T), "t");
            var field = System.Linq.Expressions.Expression.Property(paper, topicField);
            System.Linq.Expressions.Expression? any = null;
            foreach (var key in keys)
            {
                foreach (var condition in new System.Linq.Expressions.Expression[]
                {
                    System.Linq.Expressions.Expression.Equal(field, System.Linq.Expressions.Expression.Constant(key)),
                    Like(field, "StartsWith", key + "+"),
                    Like(field, "Contains", "+" + key + "+"),
                    Like(field, "EndsWith", "+" + key),
                })
                {
                    any = any is null ? condition : System.Linq.Expressions.Expression.OrElse(any, condition);
                }
            }

            return System.Linq.Expressions.Expression.Lambda<Func<T, bool>>(any ?? System.Linq.Expressions.Expression.Constant(false), paper);

            static System.Linq.Expressions.Expression Like(System.Linq.Expressions.Expression field, string method, string value) =>
                System.Linq.Expressions.Expression.AndAlso(
                    System.Linq.Expressions.Expression.NotEqual(field, System.Linq.Expressions.Expression.Constant(null, typeof(string))),
                    System.Linq.Expressions.Expression.Call(field, typeof(string).GetMethod(method, [typeof(string)])!, System.Linq.Expressions.Expression.Constant(value)));
        }
    }
}
