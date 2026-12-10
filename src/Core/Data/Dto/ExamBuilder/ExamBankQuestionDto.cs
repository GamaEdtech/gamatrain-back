namespace GamaEdtech.Data.Dto.ExamBuilder
{
    /// <summary>A question of the bank with its options and correct answer (teachers and admins only).</summary>
    public sealed class ExamBankQuestionDto
    {
        public long Id { get; set; }

        public string? Code { get; set; }

        /// <summary>fourchoice, twochoice, tf, descriptive, blank or shortanswer.</summary>
        public string? Type { get; set; }

        public string? QuestionHtml { get; set; }

        public IReadOnlyList<string?> OptionsHtml { get; set; } = [];

        /// <summary>The correct option, 1 to 4 (none for a written answer).</summary>
        public int? CorrectOption { get; set; }

        public int? Level { get; set; }

        /// <summary>The written answer (an open question's, or the worked answer of a choice question).</summary>
        public string? AnswerHtml { get; set; }

        public Uri? QuestionImage { get; set; }

        /// <summary>The options' images A to D (null where an option has none).</summary>
        public IReadOnlyList<Uri?> OptionImages { get; set; } = [];

        public Uri? AnswerImage { get; set; }

        /// <summary>Its topics, gama-api's "id+id".</summary>
        public string? Topics { get; set; }

        /// <summary>Its subject's name.</summary>
        public string? Subject { get; set; }

        /// <summary>Its topics' names, in order.</summary>
        public IReadOnlyList<string> TopicTitles { get; set; } = [];

        /// <summary>Whether the caller wrote it.</summary>
        public bool Owner { get; set; }

        /// <summary>0 waiting, 1 published, 2 personal use / rejected.</summary>
        public int Status { get; set; }
    }
}
