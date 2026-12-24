namespace GamaEdtech.Data.Dto.ExamImport
{
    /// <summary>A question to create on gama-api, or the new content of question <see cref="Id"/>.</summary>
    public sealed class SaveExamTestRequestDto
    {
        /// <summary>The caller's gama-api token.</summary>
        public required string SecretKey { get; set; }

        /// <summary>The signed-in caller here (from the MCP token), which the native source acts for.</summary>
        public long UserId { get; set; }

        /// <summary>The question to change; null creates one.</summary>
        public long? Id { get; set; }

        public int? BoardId { get; set; }

        public int? GradeId { get; set; }

        public int? CourseId { get; set; }

        public int? SubjectId { get; set; }

        public int? TopicId { get; set; }

        public int? Level { get; set; }

        /// <summary>fourchoice, twochoice, tf, descriptive, shortanswer or blank.</summary>
        public required string Type { get; set; }

        public required string QuestionHtml { get; set; }

        /// <summary>The option texts A to D; empty for the open types and for image options.</summary>
        public IReadOnlyList<string> OptionsHtml { get; set; } = [];

        /// <summary>The correct option, 1 to 4; null for the open types.</summary>
        public int? CorrectOption { get; set; }

        public string? AnswerHtml { get; set; }

        /// <summary>Where the question comes from.</summary>
        public string? Resource { get; set; }

        /// <summary>The options are images (<see cref="OptionFiles"/>).</summary>
        public bool ImageOptions { get; set; }

        /// <summary>gama-api upload keys; one left out keeps the image of a question being changed.</summary>
        public string? QuestionFile { get; set; }

        public IReadOnlyList<string> OptionFiles { get; set; } = [];

        public string? AnswerFile { get; set; }

        /// <summary>The printed marks. With <see cref="MarkPoints"/> and <see cref="NotMarkedOnline"/>: when none of the three is
        /// given, a change keeps the question's own.</summary>
        public int? Marks { get; set; }

        /// <summary>A written question's mark points (HTML), from the mark scheme.</summary>
        public IReadOnlyList<ExamMarkPointDto>? MarkPoints { get; set; }

        /// <summary>A written question answered by drawing or plotting: not marked online.</summary>
        public bool NotMarkedOnline { get; set; }
    }
}
