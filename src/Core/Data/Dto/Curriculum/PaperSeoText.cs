namespace GamaEdtech.Data.Dto.Curriculum
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Text.RegularExpressions;

    /// <summary>
    /// The parts of a paper's SEO texts that say what can be downloaded. They come from the files the paper has, never from
    /// its title: a title that promises a mark scheme the paper doesn't have loses the promise.
    /// </summary>
    public static partial class PaperSeoText
    {
        /// <summary>
        /// The title test (from 2026-12-26): papers with an even id get <c>{fileTags}</c>, and so the new title; the others
        /// keep the earlier one, to compare the two in search results. To end it, answer true (or drop the new title from
        /// the templates).
        /// </summary>
        public static bool HasNewTitle(long paperId) => paperId % 2 == 0;

        /// <summary>
        /// The paper's title with its slips put right: a comma in the paper code (<c>9700,42</c>), double spaces, and a mark
        /// scheme it doesn't have. The rest is the uploader's wording, which people do search for ("mark scheme download pdf").
        /// </summary>
        public static string? Name(string? title, bool hasAnswers)
        {
            if (string.IsNullOrWhiteSpace(title))
            {
                return null;
            }

            var name = CodeComma().Replace(title, "/");
            if (!hasAnswers)
            {
                name = MarkSchemeClaim().Replace(name, string.Empty);
            }

            return Spaces().Replace(name, " ").Trim();
        }

        /// <summary>
        /// The files as people search for them: <c>QP &amp; MS + Insert</c>. Null when there are none, and when the title
        /// already says what the file is ("... Insert &amp; mark scheme", "... Revision Note"), so it isn't said twice.
        /// </summary>
        /// <param name="name">The paper's <see cref="Name"/>.</param>
        /// <param name="files">What the paper has.</param>
        public static string? FileTags(string? name, PaperSeoFiles files)
        {
            ArgumentNullException.ThrowIfNull(files);
            if (name is null || SaysItsFiles().IsMatch(name))
            {
                return null;
            }

            var tags = (files.Question, files.MarkScheme) switch
            {
                (true, true) => "QP & MS",
                (true, false) => files.AnswersInQuestionFile ? "QP with Answers" : "QP",
                (false, true) => "MS",
                _ => null,
            };
            if (tags is null)
            {
                return null;
            }

            // One extra at most: a title has little room, and these two are the ones people search for.
            return files.ExtraCodes switch
            {
                var codes when codes.Contains("in") => $"{tags} + Insert",
                var codes when codes.Contains("sf") => $"{tags} + Audio",
                _ => tags,
            };
        }

        /// <summary>The files in words, for the description: "question paper, mark scheme and insert". Null when there are none.</summary>
        public static string? FileWords(PaperSeoFiles files)
        {
            ArgumentNullException.ThrowIfNull(files);
            List<string> words = [];
            if (files.Question)
            {
                words.Add(files.AnswersInQuestionFile && !files.MarkScheme ? "question paper with answers" : "question paper");
            }

            if (files.MarkScheme)
            {
                words.Add("mark scheme");
            }

            words.AddRange(files.ExtraNames.Select(t => Spaces().Replace(Brackets().Replace(t, string.Empty), " ").Trim().ToLowerInvariant()).Where(t => t.Length > 0).Distinct());
            return words.Count switch
            {
                0 => null,
                1 => words[0],
                _ => $"{string.Join(", ", words[..^1])} and {words[^1]}",
            };
        }

        [GeneratedRegex(@"(?<=\b[A-Z]?\d{3,4}),(?=\d{2}\b)")]
        private static partial Regex CodeComma();

        [GeneratedRegex(@"\s*(?:\b(?:with|and)\b|&|\+)\s*mark(?:ing)?\s*schemes?\b", RegexOptions.IgnoreCase)]
        private static partial Regex MarkSchemeClaim();

        [GeneratedRegex(@"\b(?:mark(?:ing)?\s*schemes?|answers?|solutions?|solved|insert|notes?|pdf)\b", RegexOptions.IgnoreCase)]
        private static partial Regex SaysItsFiles();

        [GeneratedRegex(@"\([^)]*\)")]
        private static partial Regex Brackets();

        [GeneratedRegex(@"\s+")]
        private static partial Regex Spaces();
    }

    /// <summary>What a paper has to download.</summary>
    /// <param name="Question">A question paper.</param>
    /// <param name="MarkScheme">A mark scheme file.</param>
    /// <param name="AnswersInQuestionFile">The answers are in the question paper's own file.</param>
    /// <param name="ExtraCodes">The extra files' document type codes (<see cref="CurriculumDocumentCodes"/>).</param>
    /// <param name="ExtraNames">The extra files' names, in the same order.</param>
    public sealed record PaperSeoFiles(bool Question, bool MarkScheme, bool AnswersInQuestionFile, IReadOnlyList<string> ExtraCodes, IReadOnlyList<string> ExtraNames);
}
