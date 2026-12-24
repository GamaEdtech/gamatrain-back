namespace GamaEdtech.Application.Service
{
    using System.Globalization;
    using System.Linq;

    using GamaEdtech.Common.Security;
    using GamaEdtech.Domain.Entity;

    using Microsoft.EntityFrameworkCore;

    /// <summary>A question's content as a save gives it: the place and topics as old ids, its type (gama-api's id) and its
    /// texts. Images are saved apart (the builder by key, the admin by slot).</summary>
    internal sealed record ExamQuestionContent(int? BoardId, int? GradeId, int? SubjectId, IReadOnlyList<int> TopicIds, int? Level, byte Type,
        string? QuestionHtml, IReadOnlyList<string?> OptionsHtml, int? CorrectOption, string? AnswerHtml, string? Resource, bool ImageOptions,
        ExamQuestionMarking? Marking = null);

    /// <summary>How a question is marked: its printed marks, its mark points from the mark scheme (written questions) and
    /// whether it can't be answered online (draw or plot). Null in <see cref="ExamQuestionContent"/> keeps what the question has,
    /// so a save that doesn't know these (the exam builder, an older admin form) never clears them.</summary>
    internal sealed record ExamQuestionMarking(int? Marks, IReadOnlyList<(string Text, int Marks)>? Points, bool NotMarkedOnline);

    /// <summary>
    /// What every save of an exam question does, whoever saves it (the exam builder and the MCP import through
    /// <c>NativeExamSource.SaveExamTestAsync</c>, an admin through <c>ExamAdminService</c>): the same place, texts, limits and
    /// options layout, and new codes that are not taken. Until 2026-12-09 each had its own copy, and they had drifted: the
    /// builder cut the source to 250 characters (the column holds 200, so a longer one failed to save), the admin's save never
    /// laid out the options again, and its new codes weren't checked against the existing ones.
    /// </summary>
    internal static class ExamQuestionWrites
    {
        /// <summary>The longest source (<c>ExamQuestion.Resource</c>'s column).</summary>
        internal const int MaxResourceLength = 200;

        /// <summary>Writes the content onto the question; the save turns the place and topics into its curriculum keys.</summary>
        internal static void Apply(ExamQuestion question, ExamQuestionContent content)
        {
            question.PlaceInput = new(Positive(content.BoardId), Positive(content.GradeId), Positive(content.SubjectId));
            var topics = content.TopicIds.Where(t => t > 0).Distinct().Select(t => t.ToString(CultureInfo.InvariantCulture)).ToList();
            question.TopicsInput = new(topics.Count > 0 ? string.Join('+', topics) : null);
            question.Level = content.Level is > 0 and <= byte.MaxValue ? (byte)content.Level : null;
            question.Type = content.Type;
            question.Question = content.QuestionHtml.SanitizeHtml();
            question.AnswerFull = content.AnswerHtml.SanitizeHtml();
            string?[] options = [.. Enumerable.Range(0, 4).Select(i => i < content.OptionsHtml.Count ? content.OptionsHtml[i].SanitizeHtml() : null)];
            (question.AnswerA, question.AnswerB, question.AnswerC, question.AnswerD) = (options[0], options[1], options[2], options[3]);
            question.TrueAnswer = content.CorrectOption is >= 1 and <= 4 ? (byte)content.CorrectOption : null;
            var resource = content.Resource?.Trim();
            question.Resource = string.IsNullOrEmpty(resource) ? null : resource[..Math.Min(resource.Length, MaxResourceLength)];

            if (content.Marking is { } marking)
            {
                question.Marks = marking.Marks is > 0 and <= byte.MaxValue ? (byte)marking.Marks : null;
                question.MarkPoints = ExamMarking.IsWritten(content.Type) ? ExamMarking.PointsJson(marking.Points?.Select(t => (t.Text.SanitizeHtml() ?? string.Empty, t.Marks))) : null;
                question.NotMarkedOnline = marking.NotMarkedOnline && ExamMarking.IsWritten(content.Type);
            }

            // Right to left when most of the question's letters are (Arabic, Persian, Urdu), on every save like the layout.
            question.Direction = TextDirection.Of(question.Question, [.. options, question.AnswerFull]);

            // The options' layout, worked out from the question on every save as gama-api does.
            question.AnswerViewType = ExamQuestionLayout.For(content.Type, content.ImageOptions, options);
        }

        /// <summary>Old topic ids as gama-api wrote them ("id+id"), for the content.</summary>
        internal static IReadOnlyList<int> TopicIds(string? topics) =>
            [.. (topics ?? string.Empty).Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(t => int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0).Where(t => t > 0)];

        /// <summary>A new public code (gama-api's: 6 letters and digits) that no row of <paramref name="codes"/> has.</summary>
        internal static async Task<string> NewCodeAsync(IQueryable<string?> codes)
        {
            const string alphabet = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
            while (true)
            {
                var code = string.Create(6, alphabet, (span, letters) =>
                {
                    for (var i = 0; i < span.Length; i++)
                    {
                        span[i] = letters[System.Security.Cryptography.RandomNumberGenerator.GetInt32(letters.Length)];
                    }
                });
                if (!await codes.AnyAsync(t => t == code))
                {
                    return code;
                }
            }
        }

        private static int? Positive(int? value) => value is > 0 ? value : null;
    }
}
