namespace GamaEdtech.Test.Application
{
    using System.Text.Json.Nodes;

    using GamaEdtech.Application.Service;
    using GamaEdtech.Domain.Entity;

    using Xunit;

    /// <summary>The marking rules of written questions (<c>ExamMarking</c>): the free exact match of a short answer, the marks
    /// from ticked mark points, the answer sheet and which saves keep a question's marks. See docs/business/exams-and-content.md,
    /// "Written questions".</summary>
    public sealed class ExamMarkingTests
    {
        [Theory]
        [InlineData("5", "<p>5 m/s</p>")]
        [InlineData("5 m/s", "<p>5 m/s</p>")]
        [InlineData("5m/s", "5 m/s")]
        [InlineData("5.0", "5")]
        [InlineData("1,000", "1000")]
        [InlineData("\u22123", "-3")]
        [InlineData("Photosynthesis", "<p>photosynthesis.</p>")]
        [InlineData("$x^2$", "x^2")]
        [InlineData("12", "<p>F = ma = 3 &times; 4</p><p>Answer: 12 N</p>")]
        public void AShortAnswerEqualToTheWorkedAnswerMatches(string answer, string answerFull) =>
            Assert.True(ExamMarking.ExactMatch(answer, answerFull));

        [Theory]
        [InlineData("5 km/s", "5 m/s")]
        [InlineData("50", "5")]
        [InlineData("6", "<p>Answer: 12 N</p>")]
        [InlineData("5", "<p>x = 5 or x = 3</p>")]
        [InlineData("respiration", "photosynthesis")]
        [InlineData("", "photosynthesis")]
        [InlineData("photosynthesis", null)]
        [InlineData("photosynthesis", "")]
        public void AnythingElseIsLeftToTheStudent(string answer, string? answerFull) =>
            Assert.False(ExamMarking.ExactMatch(answer, answerFull));

        [Fact]
        public void TickedMarkPointsEarnTheirMarksUpToTheQuestionsMarks()
        {
            var points = ExamMarking.Points(ExamMarking.PointsJson([("uses F = ma", 1), ("substitutes", 2), (" ", 5), ("12 N", 1)]));

            // Blank points are dropped and the rest numbered in order.
            Assert.Equal([(1, 1), (2, 2), (3, 1)], points.Select(t => (t.Id, t.Marks)));
            Assert.Equal(3, ExamMarking.AwardedForPoints(points, [1, 2, 99], max: 4));
            Assert.Equal(3, ExamMarking.AwardedForPoints(points, [1, 2, 3], max: 3));
            Assert.Empty(ExamMarking.Points("not json"));
            Assert.Null(ExamMarking.PointsJson([]));
        }

        [Fact]
        public void AWrittenAnswerIsTrimmedCutAndReadFromTextOrValue()
        {
            Assert.Equal("5", ExamMarking.WrittenText(JsonValue.Create(5)));
            Assert.Equal("a b", ExamMarking.WrittenText(new JsonObject { ["text"] = "  a b \n" }));
            Assert.Null(ExamMarking.WrittenText(new JsonObject { ["text"] = "   " }));
            Assert.Null(ExamMarking.WrittenText(null));
            Assert.Equal(ExamMarking.MaxAnswerLength, ExamMarking.WrittenText(JsonValue.Create(new string('x', 5000)))!.Length);
        }

        [Fact]
        public void ASheetIsReadFromEitherFormat()
        {
            var pairs = ExamMarking.ReadSheet("77448:4,77449:,77450:2");
            Assert.Equal(new Dictionary<long, int> { [77448] = 4, [77450] = 2 }, pairs.Choices);
            Assert.Empty(pairs.Written);

            ExamMarking.Sheet sheet = new() { Choices = { [1] = 2 }, Written = { [2] = new() { Text = "x", By = ExamMarking.Self, Awarded = 1, PointsMet = [1] } } };
            var read = ExamMarking.ReadSheet(ExamMarking.WriteSheet(sheet));
            Assert.Equal((2, "x", 1, 1), (read.Choices[1], read.Written[2].Text, read.Written[2].Awarded, read.Written[2].PointsMet!.Single()));

            // gama-api's written exams kept the raw answers.
            var raw = ExamMarking.ReadSheet("""{"5":"3","6":"because of gravity"}""");
            Assert.Equal((3, "because of gravity"), (raw.Choices[5], raw.Written[6].Text));
        }

        [Fact]
        public void OnlyExamsWithWrittenQuestionsAreMarkedByMarks()
        {
            Assert.False(ExamMarking.UsesMarks([new ExamQuestion { Type = 1 }, new ExamQuestion { Type = 8, Marks = 1 }]));
            Assert.True(ExamMarking.UsesMarks([new ExamQuestion { Type = 1 }, new ExamQuestion { Type = 32 }]));
            Assert.True(ExamMarking.UsesMarks([new ExamQuestion { Type = 1, Marks = 2 }]));
        }

        [Fact]
        public void ASaveWithoutMarkingKeepsTheQuestionsMarks()
        {
            ExamQuestion question = new() { Type = 2, Marks = 4, MarkPoints = ExamMarking.PointsJson([("a", 2)]), NotMarkedOnline = true };

            // The exam builder and an admin form that doesn't show them send none.
            ExamQuestionWrites.Apply(question, new(null, null, 1, [], null, 2, "<p>Q</p>", [], null, "<p>A</p>", null, false));
            Assert.Equal(((byte?)4, true), (question.Marks, question.NotMarkedOnline));
            Assert.NotNull(question.MarkPoints);

            // A save that sends them replaces them; a script in a mark point is cleaned out.
            ExamQuestionWrites.Apply(question, new(null, null, 1, [], null, 2, "<p>Q</p>", [], null, "<p>A</p>", null, false,
                new(3, [("<b>uses</b> F = ma<script>alert(1)</script>", 3)], false)));
            Assert.Equal(((byte?)3, false), (question.Marks, question.NotMarkedOnline));
            Assert.Equal("<b>uses</b> F = ma", ExamMarking.Points(question.MarkPoints).Single().Text);

            // Mark points and "not marked online" belong to written questions only.
            ExamQuestionWrites.Apply(question, new(null, null, 1, [], null, 1, "<p>Q</p>", ["a", "b", "c", "d"], 1, "<p>A</p>", null, false,
                new(1, [("x", 1)], true)));
            Assert.Equal(1, question.Marks!.Value);
            Assert.Null(question.MarkPoints);
            Assert.False(question.NotMarkedOnline);
        }

        [Fact]
        public void AiTotalsCountChargedAndCachedAnswersOnly()
        {
            var sheet = ExamMarking.ReadSheet(null);
            sheet.Written[1] = new() { Text = "a", By = ExamMarking.Ai, Awarded = 2, AiCharge = 900 };
            sheet.Written[2] = new() { Text = "b", By = ExamMarking.Ai, AiCharge = 900 };
            sheet.Written[3] = new() { Text = "c", By = ExamMarking.Ai, Awarded = 1 };
            sheet.Written[4] = new() { Text = "d", By = ExamMarking.Ai };
            sheet.Written[5] = new() { Text = "e", By = ExamMarking.Self, Awarded = 1 };

            sheet.Written[1].AiGems = 5;

            var (used, free, gems) = ExamMarking.AiTotals(sheet);

            Assert.Equal(2, used);
            Assert.Equal(1, free);
            Assert.Equal(6, gems); // 5 + 1 for a charge from before gem prices
        }
    }
}
