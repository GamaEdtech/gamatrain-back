namespace GamaEdtech.Test.Application
{
    using DocumentFormat.OpenXml.Packaging;

    using GamaEdtech.Application.Service;
    using GamaEdtech.Data.Dto.Game;

    using Xunit;

    using A = DocumentFormat.OpenXml.Drawing;
    using Ooxml = DocumentFormat.OpenXml.Wordprocessing;
    using W = GamaEdtech.Application.Service.ExamWordDocumentBuilder;

    /// <summary>Written questions in the exports: marks printed only on a paper with written questions, answer space
    /// sized by the marks, and the mark scheme under the question's full answer. Pure in-memory tests.</summary>
    public class ExamExportWrittenTests
    {
        private const string MarkPoint = "Uses speed = distance / time";

        [Theory]
        [InlineData("descriptive", null, false, 3, "Ruled")]
        [InlineData("descriptive", 4, false, 8, "Ruled")]
        [InlineData("shortanswer", 2, false, 1, "Dotted")]
        [InlineData("blank", null, false, 1, "Dotted")]
        [InlineData("descriptive", 1, true, 4, "Blank")]
        [InlineData("descriptive", 3, true, 6, "Blank")]
        public void AnswerSpaceFollowsTypeAndMarks(string type, int? marks, bool notMarkedOnline, int lines, string style)
        {
            var (actualLines, actualStyle) = W.AnswerSpace(new() { QuestionType = type, Marks = marks, NotMarkedOnline = notMarkedOnline });

            Assert.Equal(lines, actualLines);
            Assert.Equal(style, actualStyle.ToString());
        }

        [Fact]
        public void AChoiceQuestionGetsNoAnswerSpace() => Assert.Equal(0, W.AnswerSpace(new() { QuestionType = "fourchoice", Marks = 3 }).Lines);

        [Fact]
        public void MarksArePrintedOnlyWhenThePaperHasAWrittenQuestion()
        {
            Assert.False(W.PrintsMarks(ChoiceExam().Tests!));
            Assert.True(W.PrintsMarks(MixedExam().Tests!));
            Assert.Equal(6, W.TotalMarks(MixedExam().Tests!));
        }

        [Fact]
        public void TheFullAnswerCarriesTheMarkScheme()
        {
            var html = W.FullAnswerHtml(MixedExam().Tests![1]);

            Assert.NotNull(html);
            Assert.Contains("Mark scheme", html, StringComparison.Ordinal);
            Assert.Contains(MarkPoint, html, StringComparison.Ordinal);
            Assert.Contains("[1]", html, StringComparison.Ordinal);
        }

        [Fact]
        public async Task WordPrintsMarksAndRuledLinesForAWrittenPaper()
        {
            var text = await WordTextAsync(MixedExam());

            Assert.Contains("Total marks: 6", text, StringComparison.Ordinal);
            Assert.Contains("[4]", text, StringComparison.Ordinal);
            Assert.Contains(MarkPoint, text, StringComparison.Ordinal);
        }

        [Fact]
        public async Task WordPrintsNoMarksForAChoiceOnlyPaper()
        {
            var text = await WordTextAsync(ChoiceExam());

            Assert.DoesNotContain("Total marks", text, StringComparison.Ordinal);
            Assert.DoesNotContain("[1]", text, StringComparison.Ordinal);
        }

        [Fact]
        public async Task PdfPrintsMarksAndAnswerLinesOnlyForAWrittenPaper()
        {
            var written = (await ExamPdfHtmlBuilder.BuildAsync(MixedExam(), ExamExportImageLayoutTests.BuildBrandAssets(), null)).BodyHtml;
            var choice = (await ExamPdfHtmlBuilder.BuildAsync(ChoiceExam(), ExamExportImageLayoutTests.BuildBrandAssets(), null)).BodyHtml;

            Assert.Contains("class=\"total-marks\"", written, StringComparison.Ordinal);
            Assert.Contains("class=\"marks\">[4]<", written, StringComparison.Ordinal);
            Assert.Equal(8, Count(written, "class=\"aline ruled\""));
            Assert.Equal(1, Count(written, "class=\"aline dotted\""));
            Assert.Contains(MarkPoint, written, StringComparison.Ordinal);

            Assert.DoesNotContain("class=\"total-marks\"", choice, StringComparison.Ordinal);
            Assert.DoesNotContain("class=\"marks\"", choice, StringComparison.Ordinal);
            Assert.DoesNotContain("class=\"aline", choice, StringComparison.Ordinal);
        }

        [Fact]
        public async Task PowerPointShowsTheMarkSchemeOnTheFullAnswerSlide()
        {
            var png = ExamExportImageLayoutTests.PngBytes(8, 8);
            var bytes = await ExamPresentationBuilder.BuildAsync(MixedExam(), new(png, png, png, png, null), new Lazy<HttpClient>(() => new HttpClient()));

            using var stream = new MemoryStream(bytes);
            using var deck = PresentationDocument.Open(stream, false);
            var slides = deck.PresentationPart!.SlideParts.Select(t => string.Join(" ", t.Slide!.Descendants<A.Text>().Select(text => text.Text))).ToList();

            Assert.Contains(slides, t => t.Contains("FULL ANSWER", StringComparison.Ordinal) && t.Contains(MarkPoint, StringComparison.Ordinal));
        }

        private static async Task<string> WordTextAsync(ExamInformationResponseDto exam)
        {
            var bytes = await W.BuildAsync(exam, ExamExportImageLayoutTests.BuildBrandAssets(), null, new Lazy<HttpClient>(() => new HttpClient()), googleDocsCompatible: false);

            using var stream = new MemoryStream(bytes);
            using var document = WordprocessingDocument.Open(stream, false);
            return string.Concat(document.MainDocumentPart!.Document!.Body!.Descendants<Ooxml.Text>().Select(t => t.Text));
        }

        private static int Count(string text, string value)
        {
            var count = 0;
            for (var at = text.IndexOf(value, StringComparison.Ordinal); at >= 0; at = text.IndexOf(value, at + value.Length, StringComparison.Ordinal))
            {
                count++;
            }

            return count;
        }

        private static ExamInformationResponseDto ChoiceExam() => new()
        {
            Exam = new() { Title = "Choice only", TestsCount = 1 },
            Tests =
            [
                new()
                {
                    Question = "<p>Which quantity is a vector?</p>",
                    QuestionType = "fourchoice",
                    OptionA = "density",
                    OptionB = "mass",
                    OptionC = "pressure",
                    OptionD = "weight",
                    CorrectOption = 'D',
                    AnswerHtml = "<p>Weight has a direction.</p>",
                },
            ],
        };

        private static ExamInformationResponseDto MixedExam() => new()
        {
            Exam = new() { Title = "Written", TestsCount = 3 },
            Tests =
            [
                ChoiceExam().Tests![0],
                new()
                {
                    Question = "<p>A car travels 100 m in 20 s. Calculate its average speed.</p>",
                    QuestionType = "descriptive",
                    Marks = 4,
                    AnswerHtml = "<p>speed = 100 / 20 = 5 m/s</p>",
                    MarkPoints = [new() { Text = MarkPoint, Marks = 1 }, new() { Text = "5 m/s", Marks = 3 }],
                },
                new()
                {
                    Question = "<p>Green plants make their food by ____.</p>",
                    QuestionType = "blank",
                    AnswerHtml = "<p>photosynthesis</p>",
                },
            ],
        };
    }
}
