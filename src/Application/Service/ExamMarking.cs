namespace GamaEdtech.Application.Service
{
    using System.Globalization;
    using System.Net;
    using System.Text;
    using System.Text.Json;
    using System.Text.Json.Nodes;
    using System.Text.Json.Serialization;
    using System.Text.RegularExpressions;

    using GamaEdtech.Domain.Entity;

    /// <summary>
    /// How exam questions are marked (docs/business/exams-and-content.md, "Written questions"): a choice question by code, a
    /// written one (descriptive, short answer, fill in the blank) by a free exact match against its worked answer or else by the
    /// student (self-marking), and a question that can't be answered online not at all. An exam with no written question keeps
    /// gama-api's sheet and score (3 per right answer); one with written questions keeps a JSON <see cref="Sheet"/> and scores
    /// marks earned out of marks available.
    /// </summary>
    internal static partial class ExamMarking
    {
        /// <summary>The longest written answer kept, in characters.</summary>
        internal const int MaxAnswerLength = 2000;

        /// <summary>The most mark points a question can have.</summary>
        internal const int MaxMarkPoints = 20;

        /// <summary>The longest mark point, in characters.</summary>
        internal const int MaxMarkPointLength = 500;

        internal const string Auto = "auto";
        internal const string Self = "self";

        /// <summary>Marked by the AI against the mark points (docs/business/exams-and-content.md, "AI marking").</summary>
        internal const string Ai = "ai";
        internal const string None = "none";

        private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };

        /// <summary>descriptive (2), fill in the blank (16) and short answer (32): answered in words, not by a choice.</summary>
        internal static bool IsWritten(byte? type) => type is 2 or 16 or 32;

        /// <summary>The types the free exact match is tried on: one word, number or phrase. A descriptive answer rarely matches
        /// its worked answer word for word.</summary>
        internal static bool IsShort(byte? type) => type is 16 or 32;

        /// <summary>The question's marks; 1 when none are printed.</summary>
        internal static int MarksOf(ExamQuestion question) => question.Marks is > 0 ? question.Marks.Value : 1;

        /// <summary>How the question is marked: <see cref="None"/> (not online), <see cref="Self"/> (written: exact match first,
        /// then the student) or <see cref="Auto"/> (a choice).</summary>
        internal static string MarkedBy(ExamQuestion question) => question switch
        {
            { NotMarkedOnline: true } => None,
            _ when IsWritten(question.Type) => Self,
            _ => Auto,
        };

        /// <summary>Whether the exam is marked by marks (and keeps a JSON sheet): it has a written question, one not marked
        /// online, or one worth more than 1 mark. Otherwise gama-api's sheet and score stay exactly as they were.</summary>
        internal static bool UsesMarks(IEnumerable<ExamQuestion> questions) =>
            questions.Any(t => t.NotMarkedOnline || IsWritten(t.Type) || t.Marks is > 1);

        /// <summary>The stored mark points, or none when there are none or they don't read.</summary>
        internal static IReadOnlyList<MarkPoint> Points(string? json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return [];
            }

            try
            {
                return JsonSerializer.Deserialize<List<MarkPoint>>(json, JsonOptions)?.Where(t => t.Id > 0 && t.Marks > 0).ToList() ?? [];
            }
            catch (JsonException)
            {
                return [];
            }
        }

        /// <summary>The mark points to store: trimmed, numbered 1, 2, 3... in order; null for none.</summary>
        internal static string? PointsJson(IEnumerable<(string Text, int Marks)>? points)
        {
            var list = (points ?? []).Select(t => (Text: t.Text?.Trim() ?? string.Empty, t.Marks)).Where(t => t.Text.Length > 0).ToList();
            return list.Count == 0
                ? null
                : JsonSerializer.Serialize(list.Select((t, i) => new MarkPoint { Id = i + 1, Text = t.Text, Marks = t.Marks }), JsonOptions);
        }

        /// <summary>A student's written answer from the submit: the text of <c>{"text": ...}</c>, or the value itself (a short
        /// answer "5" can come as the number 5); trimmed, at most <see cref="MaxAnswerLength"/> characters, null when empty.</summary>
        internal static string? WrittenText(JsonNode? value)
        {
            var text = value switch
            {
                JsonObject answer => answer["text"] is JsonValue t ? t.ToString() : null,
                JsonValue v => v.ToString(),
                _ => null,
            };
            text = text?.Replace("\0", string.Empty, StringComparison.Ordinal).Trim();
            return string.IsNullOrEmpty(text) ? null : text[..Math.Min(text.Length, MaxAnswerLength)];
        }

        /// <summary>
        /// Whether a short answer is the worked answer: the same after case, spaces, HTML and TeX dollar signs are set aside; a
        /// number also when it has the same value and either no unit or the same one ("5", "5.0" and "5 m/s" for "5 m/s"). The
        /// worked answer is tried whole and, when its last line is labelled "Answer:", that line alone. Never true for an
        /// empty worked answer.
        /// </summary>
        internal static bool ExactMatch(string? answer, string? answerFullHtml)
        {
            var given = Normalize(answer);
            return given.Length > 0 && Candidates(answerFullHtml).Any(t => t.Length > 0 && (t == given || SameNumber(given, t)));
        }

        /// <summary>The marks of the mark points ticked, at most the question's marks; ids that aren't its points don't count.</summary>
        internal static int AwardedForPoints(IReadOnlyList<MarkPoint> points, IEnumerable<int> ticked, int max)
        {
            var chosen = ticked.ToHashSet();
            return Math.Min(points.Where(t => chosen.Contains(t.Id)).Sum(t => t.Marks), max);
        }

        /// <summary>What AI marking of a sheet cost: answers charged to the AiMarking quota (a failed answer is refunded and no
        /// longer counts), the gems they took, and answers the AI cache marked free.</summary>
        internal static (int Used, int Free, int Gems) AiTotals(Sheet sheet)
        {
            var ai = sheet.Written.Values.Where(t => t.By == Ai).ToList();
            var charged = ai.Where(t => t.AiCharge is not null).ToList();
            return (charged.Count, ai.Count(t => t.AiCharge is null && t.Awarded is not null), charged.Sum(t => t.AiGems ?? 1));
        }

        /// <summary>A question the AI can mark: written, answered online, with mark points from the mark scheme.</summary>
        internal static bool AiMarkable(ExamQuestion question) =>
            !question.NotMarkedOnline && IsWritten(question.Type) && Points(question.MarkPoints).Count > 0;

        /// <summary>An answer the AI can mark: one the student wrote (not one the exact match already marked) to an
        /// <see cref="AiMarkable(ExamQuestion)"/> question.</summary>
        internal static bool AiMarkable(ExamQuestion question, WrittenAnswer written) =>
            written.By == Self && !string.IsNullOrEmpty(written.Text) && AiMarkable(question);

        /// <summary>Reads a stored sheet: the JSON sheet, or gama-api's "question:choice" pairs as choices only.</summary>
        internal static Sheet ReadSheet(string? stored)
        {
            if (!string.IsNullOrWhiteSpace(stored) && stored.TrimStart().StartsWith('{'))
            {
                try
                {
                    var node = JsonNode.Parse(stored) as JsonObject ?? [];
                    if (node.ContainsKey("v"))
                    {
                        return node.Deserialize<Sheet>(JsonOptions) ?? new();
                    }

                    // gama-api's written exams kept the raw answers object (none was submitted here before 2026-12-24).
                    Sheet raw = new();
                    foreach (var (key, value) in node)
                    {
                        if (long.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && value is JsonValue v)
                        {
                            if (long.TryParse(v.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var choice) && choice is >= 1 and <= 4)
                            {
                                raw.Choices[id] = (int)choice;
                            }
                            else if (WrittenText(v) is { } text)
                            {
                                raw.Written[id] = new() { Text = text, By = Self };
                            }
                        }
                    }

                    return raw;
                }
                catch (JsonException)
                {
                    return new();
                }
            }

            Sheet pairs = new();
            foreach (var pair in (stored ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var parts = pair.Split(':');
                if (parts.Length == 2 && long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                    && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var choice))
                {
                    pairs.Choices[id] = choice;
                }
            }

            return pairs;
        }

        internal static string WriteSheet(Sheet sheet) => JsonSerializer.Serialize(sheet, JsonOptions);

        /// <summary>
        /// Marks one question of a submitted sheet: the marks it can earn (<c>Max</c>, 0 when not marked online), what it earned so
        /// far and how. A choice earns its marks when right and loses a third of them when wrong with negative marking; a written
        /// answer earns what the exact match or the student gave it, nothing while it waits to be self-marked.
        /// </summary>
        internal static Mark MarkOf(ExamQuestion question, Sheet sheet, bool negative)
        {
            var max = MarksOf(question);
            if (question.NotMarkedOnline)
            {
                return new(None, 0, null, MarkOutcome.NotMarked);
            }

            if (IsWritten(question.Type))
            {
                return WrittenMark(sheet.Written.GetValueOrDefault(question.Id), max);
            }

            if (!sheet.Choices.TryGetValue(question.Id, out var chosen) || chosen is < 1 or > 4)
            {
                return new(Auto, max, 0, MarkOutcome.NoAnswer);
            }

            var penalty = negative ? -max / 3m : 0;
            return chosen == question.TrueAnswer ? new(Auto, max, max, MarkOutcome.Right) : new(Auto, max, penalty, MarkOutcome.Wrong);
        }

        private static Mark WrittenMark(WrittenAnswer? written, int max) => written switch
        {
            null or { Text: null or "" } => new(Auto, max, 0, MarkOutcome.NoAnswer),
            { By: Auto, Awarded: int awarded } when awarded >= max => new(Auto, max, awarded, MarkOutcome.Right),
            { By: Auto } => new(Auto, max, written.Awarded ?? 0, MarkOutcome.Wrong),
            { By: Ai, Awarded: null } => new(Ai, max, null, MarkOutcome.Marking),
            { By: Ai } => new(Ai, max, written.Awarded, MarkOutcome.AiMarked),
            { Awarded: null } => new(Self, max, null, MarkOutcome.ToMark),
            _ => new(Self, max, written.Awarded, MarkOutcome.SelfMarked),
        };

        /// <summary>A percent rounded to one decimal, as gama-api rounds its scores; 0 when nothing can be earned.</summary>
        internal static decimal Percent(decimal earned, int available) =>
            available > 0 ? Math.Round(earned * 100m / available, 1, MidpointRounding.AwayFromZero) : 0;

        private static IEnumerable<string> Candidates(string? html)
        {
            var text = PlainText(html);
            yield return Normalize(text);
            var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (lines.Length > 0 && AnswerLabelRegex().Match(lines[^1]) is { Success: true } label)
            {
                yield return Normalize(label.Groups["value"].Value);
            }
        }

        /// <summary>The text of question or answer HTML: tags removed, block ends as new lines, entities decoded.</summary>
        internal static string PlainTextOf(string? html) => PlainText(html).Trim();

        private static string PlainText(string? html)
        {
            if (string.IsNullOrEmpty(html))
            {
                return string.Empty;
            }

            var text = BlockEndRegex().Replace(html, "\n");
            return WebUtility.HtmlDecode(TagRegex().Replace(text, string.Empty));
        }

        /// <summary>The answer as compared: HTML, spaces, case and TeX dollar signs set aside, dashes as hyphens.</summary>
        internal static string Normalize(string? value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            StringBuilder builder = new(value.Length);
            foreach (var c in PlainText(value).Normalize(NormalizationForm.FormKC))
            {
                if (char.IsWhiteSpace(c) || c == '$')
                {
                    continue;
                }

                // The minus sign and dashes as a hyphen, so "−5" and "-5" are the same.
                _ = builder.Append(c is '\u2212' or '\u2013' or '\u2014' ? '-' : char.ToLowerInvariant(c));
            }

            return builder.ToString().TrimEnd('.');
        }

        private static bool SameNumber(string given, string expected)
        {
            static (decimal Value, string Unit)? Split(string text)
            {
                var match = NumberRegex().Match(text);
                return match.Success && decimal.TryParse(match.Groups["number"].Value.Replace(",", string.Empty, StringComparison.Ordinal),
                    NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number)
                    ? (number, match.Groups["unit"].Value)
                    : null;
            }

            return Split(given) is { } a && Split(expected) is { } b && a.Value == b.Value && (a.Unit.Length == 0 || a.Unit == b.Unit);
        }

        [GeneratedRegex(@"<\s*(br\s*/?|/p|/div|/li|/h\d)\s*>", RegexOptions.IgnoreCase)]
        private static partial Regex BlockEndRegex();

        [GeneratedRegex("<[^>]*>")]
        private static partial Regex TagRegex();

        [GeneratedRegex(@"^\s*(final\s+)?answers?\s*[:=]\s*(?<value>.+)$", RegexOptions.IgnoreCase)]
        private static partial Regex AnswerLabelRegex();

        /// <summary>A whole number or decimal (commas between thousands allowed), then a unit or nothing.</summary>
        [GeneratedRegex(@"^(?<number>[-+]?(\d{1,3}(,\d{3})+|\d+)(\.\d+)?|[-+]?\.\d+)(?<unit>[^\d].*)?$")]
        private static partial Regex NumberRegex();

        /// <summary>A mark point of the mark scheme.</summary>
        internal sealed class MarkPoint
        {
            public int Id { get; set; }

            public string Text { get; set; } = string.Empty;

            public int Marks { get; set; }
        }

        /// <summary>The JSON answer sheet of an exam with written questions.</summary>
        internal sealed class Sheet
        {
            [JsonPropertyName("v")]
            public int Version { get; set; } = 2;

            /// <summary>The chosen option, 1 to 4, per choice question answered.</summary>
            public Dictionary<long, int> Choices { get; set; } = [];

            /// <summary>When the attempt was sent for AI marking (once per attempt), null when never.</summary>
            [JsonPropertyName("aiAt")]
            public DateTimeOffset? AiRequestedAt { get; set; }

            /// <summary>The answer and its marks per written question answered.</summary>
            public Dictionary<long, WrittenAnswer> Written { get; set; } = [];
        }

        internal sealed class WrittenAnswer
        {
            public string? Text { get; set; }

            /// <summary><see cref="Auto"/> (the exact match gave it full marks), <see cref="Self"/> (the student marks it) or
            /// <see cref="Ai"/> (the AI marks it; <see cref="Awarded"/> is null while it is marking).</summary>
            public string By { get; set; } = Self;

            /// <summary>The marks given; null while it waits to be self-marked.</summary>
            public int? Awarded { get; set; }

            /// <summary>The mark points the student ticked.</summary>
            [JsonPropertyName("points")]
            public IReadOnlyList<int>? PointsMet { get; set; }

            /// <summary>The AI's short feedback, for an AI-marked answer.</summary>
            public string? Feedback { get; set; }

            /// <summary>The student's own marks before the AI marked it, kept as history.</summary>
            public int? SelfAwarded { get; set; }

            [JsonPropertyName("selfPoints")]
            public IReadOnlyList<int>? SelfPointsMet { get; set; }

            /// <summary>The subscription whose AI marking quota paid for this answer (so a retried job never charges it again and a
            /// failed one refunds it); null when nothing was charged (a cached mark).</summary>
            public long? AiCharge { get; set; }

            /// <summary>The gems that charge took (the price per answer when it was charged), refunded in full on a failure;
            /// null on a charge from before gem prices, which took 1.</summary>
            [JsonPropertyName("aiGems")]
            public int? AiGems { get; set; }
        }

        internal enum MarkOutcome
        {
            Right,
            Wrong,
            NoAnswer,
            ToMark,
            SelfMarked,
            NotMarked,

            /// <summary>Waiting for the AI.</summary>
            Marking,

            /// <summary>Marked by the AI.</summary>
            AiMarked,
        }

        /// <summary>A question's marking: how (<see cref="Auto"/>, <see cref="Self"/>, <see cref="None"/>), the marks it can earn,
        /// what it earned (null while it waits to be self-marked) and the outcome.</summary>
        internal readonly record struct Mark(string By, int Max, decimal? Awarded, MarkOutcome Outcome);
    }
}
