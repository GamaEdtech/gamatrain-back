namespace GamaEdtech.Test.Application
{
    using GamaEdtech.Data.Dto.Game;

    using Xunit;

    using W = GamaEdtech.Application.Service.ExamWordDocumentBuilder;

    /// <summary>The exports print only the options a question has: two-choice and true/false questions print A and B, never
    /// empty 3 and 4 badges (they did until 2026-12-24).</summary>
    public class ExamExportOptionCountTests
    {
        [Fact]
        public void ATwoOptionQuestionPrintsTwoOptionsSideBySide()
        {
            var test = new ExamInformationResponseDto.TestDto { QuestionType = "tf", OptionA = "True", OptionB = "False", AnswerViewType = "4" };

            var options = W.GetOptionModels(test);

            Assert.Equal(["1", "2"], options.Select(t => t.Number));
            Assert.Equal(W.QuestionLayoutType.Text2x2, W.ClassifyLayout(test, options));
        }

        [Fact]
        public void FourShortOptionsStayOnOneRow()
        {
            var test = new ExamInformationResponseDto.TestDto { QuestionType = "fourchoice", OptionA = "Joule", OptionB = "Newton", OptionC = "Watt", OptionD = "Pascal" };

            var options = W.GetOptionModels(test);

            Assert.Equal(4, options.Length);
            Assert.Equal(W.QuestionLayoutType.TextHorizontal, W.ClassifyLayout(test, options));
        }

        [Fact]
        public void APictureOptionCountsAndAQuestionWithNoOptionsPrintsNone()
        {
            Assert.Equal(2, W.GetOptionModels(new() { OptionAFile = "a.png", OptionBFile = "b.png", OptionC = "<p> </p>" }).Length);

            var none = new ExamInformationResponseDto.TestDto { QuestionType = "fourchoice" };
            Assert.Empty(W.GetOptionModels(none));
            Assert.Equal(W.QuestionLayoutType.TextVertical, W.ClassifyLayout(none, []));
        }
    }
}
