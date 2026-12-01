namespace GamaEdtech.Application.Service
{
    using System.Globalization;

    /// <summary>
    /// How content rows keep a few list fields, in the formats gama-api used and the rows copied from it still hold: an
    /// exam's question ids, a lookup item's parents, a flag in its metadata, a tutorial's keywords.
    /// </summary>
    internal static class ContentFields
    {
        /// <summary>The separator between a tutorial's keywords.</summary>
        internal const string KeywordSeparator = " | ";

        /// <summary>An exam's question ids, kept as <c>1,2,3</c>.</summary>
        internal static IEnumerable<long> QuestionIdsOf(string? questionIds) =>
            (questionIds ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(t => long.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0).Where(t => t > 0);

        /// <summary>A lookup item's parent keys, kept as <c>a+b</c>.</summary>
        internal static List<string> ParentKeys(string? parent) =>
            [.. (parent ?? string.Empty).Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(t => t.Length is > 0 and <= 50)
                .Distinct(StringComparer.Ordinal)];

        /// <summary>A true/false flag in an item's metadata JSON (<c>1</c>, <c>"1"</c>, <c>true</c>); null when it is not there.</summary>
        internal static bool? MetadataFlag(string? metadata, string name)
        {
            if (metadata is null)
            {
                return null;
            }

            try
            {
                using var json = System.Text.Json.JsonDocument.Parse(metadata);
                return json.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object || !json.RootElement.TryGetProperty(name, out var value)
                    ? null
                    : value.ValueKind switch
                    {
                        System.Text.Json.JsonValueKind.True => true,
                        System.Text.Json.JsonValueKind.False => false,
                        System.Text.Json.JsonValueKind.Null => null,
                        _ => value.ToString() is "1" or "true",
                    };
            }
            catch (System.Text.Json.JsonException)
            {
                return null;
            }
        }

        /// <summary>Keywords as stored: joined by " | ", whole keywords only up to 2000 characters.</summary>
        internal static string JoinKeywords(IEnumerable<string> keywords)
        {
            List<string> kept = [];
            var length = 0;
            foreach (var keyword in keywords.Select(t => t.Replace("|", " ", StringComparison.Ordinal).Trim()).Where(t => t.Length > 0))
            {
                var added = keyword.Length + (kept.Count > 0 ? KeywordSeparator.Length : 0);
                if (length + added > 2000)
                {
                    break;
                }

                kept.Add(keyword);
                length += added;
            }

            return string.Join(KeywordSeparator, kept);
        }
    }
}
