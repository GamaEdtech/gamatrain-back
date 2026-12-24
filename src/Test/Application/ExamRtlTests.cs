namespace GamaEdtech.Test.Application
{
    using DocumentFormat.OpenXml.Packaging;

    using GamaEdtech.Application.Service;
    using GamaEdtech.Data.Dto.Game;
    using GamaEdtech.Domain.Entity;

    using Xunit;

    using A = DocumentFormat.OpenXml.Drawing;
    using Ooxml = DocumentFormat.OpenXml.Wordprocessing;
    using W = GamaEdtech.Application.Service.ExamWordDocumentBuilder;

    /// <summary>Right-to-left questions (Arabic, Persian, Urdu): the direction worked out from the text, and the exports
    /// mirroring such a question. Pure in-memory tests.</summary>
    public class ExamRtlTests
    {
        private const string Persian = "کدام کمیت برداری است؟";
        private const string Urdu = "پودے اپنی خوراک کس عمل کے ذریعے بناتے ہیں؟";

        [Theory]
        [InlineData("<p>" + Persian + "</p>", "rtl")]
        [InlineData("<p>" + Urdu + "</p>", "rtl")]
        [InlineData("<p>ما هي وحدة قياس القوة؟</p>", "rtl")]
        [InlineData("<p>Which quantity is a vector?</p>", "ltr")]
        [InlineData("<p>نیروی <span class=\"math-tex\">\\(F = ma\\,\\text{newton force}\\)</span> چیست؟</p>", "rtl")]
        [InlineData("<p>What does <b>کتاب</b> mean in English?</p>", "ltr")]
        [InlineData("", "ltr")]
        public void TheQuestionTextDecides(string html, string expected) => Assert.Equal(expected, TextDirection.Of(html, []));

        [Fact]
        public void AQuestionWithoutLettersGoesByItsOptionsAndAnswer() =>
            Assert.Equal("rtl", TextDirection.Of("<p><img src=\"x.png\" /></p>", ["چگالی", "جرم", null, "وزن", "<p>وزن</p>"]));

        [Fact]
        public void ASaveWorksTheDirectionOut()
        {
            var question = new ExamQuestion { Direction = "ltr" };
            ExamQuestionWrites.Apply(question, new(null, null, 1, [], null, 1, $"<p>{Persian}</p>", ["چگالی", "جرم", "فشار", "وزن"], 4, null, null, false));
            Assert.Equal("rtl", question.Direction);

            ExamQuestionWrites.Apply(question, new(null, null, 1, [], null, 1, "<p>Which quantity is a vector?</p>", ["density", "mass", "pressure", "weight"], 4, null, null, false));
            Assert.Equal("ltr", question.Direction);
        }

        [Fact]
        public void AStoredQuestionShowsByItsText()
        {
            // Saved before the direction was worked out: "ltr" whatever the language.
            Assert.Equal("rtl", TextDirection.Of(new ExamQuestion { Direction = "ltr", Question = $"<p>{Urdu}</p>" }));
            Assert.Equal("rtl", TextDirection.Of(new ExamQuestion { Direction = "rtl", Question = "<p>x</p>" }));
            Assert.Equal("ltr", TextDirection.Of(new ExamQuestion { Direction = "ltr", Question = "<p>Define work.</p>" }));
        }

        [Fact]
        public async Task WordMirrorsOnlyTheRightToLeftQuestion()
        {
            var bytes = await W.BuildAsync(Exam(), ExamExportImageLayoutTests.BuildBrandAssets(), null, new Lazy<HttpClient>(() => new HttpClient()), googleDocsCompatible: false);

            using var stream = new MemoryStream(bytes);
            using var document = WordprocessingDocument.Open(stream, false);
            var body = document.MainDocumentPart!.Document!.Body!;
            var persian = body.Descendants<Ooxml.Paragraph>().First(t => t.InnerText.Contains(Persian, StringComparison.Ordinal));
            var english = body.Descendants<Ooxml.Paragraph>().First(t => t.InnerText.Contains("Which quantity", StringComparison.Ordinal));

            Assert.NotNull(persian.ParagraphProperties?.BiDi);
            Assert.Contains(persian.Descendants<Ooxml.Run>(), t => t.RunProperties?.RightToLeftText is not null && t.RunProperties.FontSizeComplexScript is not null);
            Assert.NotNull(persian.Ancestors<Ooxml.Table>().First().GetFirstChild<Ooxml.TableProperties>()?.BiDiVisual);

            Assert.Null(english.ParagraphProperties?.BiDi);
            Assert.Null(english.Ancestors<Ooxml.Table>().First().GetFirstChild<Ooxml.TableProperties>()?.BiDiVisual);
        }

        [Fact]
        public async Task PdfMirrorsTheRightToLeftQuestionAndBringsTheFont()
        {
            var rtl = (await ExamPdfHtmlBuilder.BuildAsync(Exam(), ExamExportImageLayoutTests.BuildBrandAssets(), null)).BodyHtml;
            var ltr = (await ExamPdfHtmlBuilder.BuildAsync(EnglishOnly(), ExamExportImageLayoutTests.BuildBrandAssets(), null)).BodyHtml;

            Assert.Equal(2, Count(rtl, "<div class=\"question\" dir=\"rtl\">")); // the question and its full answer
            Assert.Contains("@font-face{font-family:'Noto Naskh Arabic'", rtl, StringComparison.Ordinal);
            Assert.DoesNotContain("dir=\"rtl\"", ltr, StringComparison.Ordinal);
            Assert.DoesNotContain("@font-face", ltr, StringComparison.Ordinal);
        }

        [Fact]
        public async Task PowerPointLaysTheRightToLeftQuestionOutFromTheRight()
        {
            var png = ExamExportImageLayoutTests.PngBytes(8, 8);
            var bytes = await ExamPresentationBuilder.BuildAsync(Exam(), new(png, png, png, png, null), new Lazy<HttpClient>(() => new HttpClient()));

            using var stream = new MemoryStream(bytes);
            using var deck = PresentationDocument.Open(stream, false);
            var slides = deck.PresentationPart!.SlideParts.Select(t => t.Slide!).ToList();
            var persian = slides.First(t => t.InnerText.Contains(Persian, StringComparison.Ordinal));
            var english = slides.First(t => t.InnerText.Contains("Which quantity", StringComparison.Ordinal) && !t.InnerText.Contains("ANSWER", StringComparison.Ordinal));

            var paragraph = persian.Descendants<A.Paragraph>().First(t => t.InnerText.Contains(Persian, StringComparison.Ordinal));
            Assert.True(paragraph.ParagraphProperties?.RightToLeft?.Value);
            Assert.Equal(A.TextAlignmentTypeValues.Right, paragraph.ParagraphProperties?.Alignment?.Value);

            // The number badge: right of the question text on the Persian slide, left of it on the English one.
            Assert.True(BadgeX(persian, "1") > TextX(persian, Persian));
            Assert.True(BadgeX(english, "2") < TextX(english, "Which quantity"));
        }

        private static long TextX(DocumentFormat.OpenXml.Presentation.Slide slide, string text) =>
            OffsetX(slide.Descendants<DocumentFormat.OpenXml.Presentation.Shape>().First(t => t.InnerText.Contains(text, StringComparison.Ordinal)));

        private static long BadgeX(DocumentFormat.OpenXml.Presentation.Slide slide, string number) =>
            OffsetX(slide.Descendants<DocumentFormat.OpenXml.Presentation.Shape>().First(t => t.InnerText == number));

        private static long OffsetX(DocumentFormat.OpenXml.OpenXmlElement shape) => shape.Descendants<A.Offset>().First().X!.Value;

        private static int Count(string text, string value)
        {
            var count = 0;
            for (var at = text.IndexOf(value, StringComparison.Ordinal); at >= 0; at = text.IndexOf(value, at + value.Length, StringComparison.Ordinal))
            {
                count++;
            }

            return count;
        }

        private static ExamInformationResponseDto.TestDto PersianQuestion() => new()
        {
            Question = $"<p>{Persian}</p>",
            QuestionType = "fourchoice",
            OptionA = "چگالی",
            OptionB = "جرم",
            OptionC = "فشار",
            OptionD = "وزن",
            CorrectOption = 'D',
            AnswerHtml = "<p>وزن جهت دارد.</p>",
            Direction = "rtl",
        };

        private static ExamInformationResponseDto.TestDto EnglishQuestion() => new()
        {
            Question = "<p>Which quantity is measured in joules?</p>",
            QuestionType = "fourchoice",
            OptionA = "force",
            OptionB = "energy",
            OptionC = "power",
            OptionD = "pressure",
            CorrectOption = 'B',
            AnswerHtml = "<p>Energy.</p>",
            Direction = "ltr",
        };

        private static ExamInformationResponseDto Exam() => new()
        {
            Exam = new() { Title = "Mixed", TestsCount = 2 },
            Tests = [PersianQuestion(), EnglishQuestion()],
        };

        private static ExamInformationResponseDto EnglishOnly() => new()
        {
            Exam = new() { Title = "English", TestsCount = 1 },
            Tests = [EnglishQuestion()],
        };
    }
}
