namespace GamaEdtech.Data.Dto.Curriculum
{
    using System;
    using System.Collections.Generic;

    /// <summary>
    /// The document type codes code relies on: a paper's own files, and how the extra files are named in a paper's SEO
    /// description. Kept from the curriculum copy's rules when the copy was removed (2026-12-03).
    /// </summary>
    public static class CurriculumDocumentCodes
    {
        /// <summary>The question paper's and mark scheme's document types: columns of a paper, not extra file types.</summary>
        public const string QuestionPaperCode = "qp";

        /// <inheritdoc cref="QuestionPaperCode"/>
        public const string MarkSchemeCode = "ms";

        /// <summary>The question paper as a Word file: its own document type since prices follow the type (it cost more by its
        /// format before).</summary>
        public const string QuestionPaperWordCode = "qpw";

        /// <summary>How a paper's extra files are named in its SEO description (useCambridgeSeo), by document type code.</summary>
        public static readonly IReadOnlyDictionary<string, string> SeoFileLabels = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["in"] = "insert",
            ["sf"] = "sound file (SF)",
            ["ci"] = "confidential instructions",
            ["tn"] = "teacher's notes",
            ["qr"] = "transcript (QR)",
            ["i2"] = "map file",
            ["pm"] = "pre released material",
        };

        /// <summary>Whether a document type is one of a paper's own files (question paper, its Word file, mark scheme) rather
        /// than an extra file type.</summary>
        public static bool IsPaperFile(string? code) => code is QuestionPaperCode or QuestionPaperWordCode or MarkSchemeCode;
    }
}
