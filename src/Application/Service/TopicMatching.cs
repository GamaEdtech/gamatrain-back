namespace GamaEdtech.Application.Service
{
    /// <summary>
    /// The match on a content's "+"-joined topic field (<c>CoreTopicIds</c>), shared by every source that lists content by
    /// topic. Which topics a list brings in (a topic's links to other boards) is the curriculum's (<see cref="CurriculumLinking"/>);
    /// gama-api's own link chain (<c>LegacyTaxonomyRelations</c>) is no longer read since 2026-12-02.
    /// </summary>
    internal static class TopicMatching
    {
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
