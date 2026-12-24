namespace GamaEdtech.Application.Service
{
    using System.Net;
    using System.Text.RegularExpressions;

    using GamaEdtech.Domain.Entity;

    /// <summary>
    /// Which way a question's text runs: "rtl" when most of its letters are in a right-to-left script (Arabic, Persian, Urdu,
    /// Hebrew), otherwise "ltr". Formulas don't count (their letters are Latin whatever the language), and neither do tags.
    /// A question with no letters (an image only) goes by its options and answer instead. See
    /// docs/business/exams-and-content.md, "Right-to-left questions".
    /// </summary>
    internal static partial class TextDirection
    {
        internal const string Rtl = "rtl";
        internal const string Ltr = "ltr";

        /// <summary>The direction of a question as it is saved: worked out from its texts, the question first.</summary>
        internal static string Of(string? questionHtml, IEnumerable<string?> otherHtml)
        {
            var (rtl, ltr) = Count(questionHtml);
            if (rtl + ltr == 0)
            {
                foreach (var html in otherHtml)
                {
                    var (r, l) = Count(html);
                    rtl += r;
                    ltr += l;
                }
            }

            return rtl > ltr ? Rtl : Ltr;
        }

        /// <summary>The direction to show a stored question in: a stored "rtl" stands, otherwise its text decides (questions
        /// saved before 2026-12-24 all say "ltr", whatever their language).</summary>
        internal static string Of(ExamQuestion question) => string.Equals(question.Direction, Rtl, StringComparison.OrdinalIgnoreCase)
            ? Rtl
            : Of(question.Question, [question.AnswerA, question.AnswerB, question.AnswerC, question.AnswerD, question.AnswerFull]);

        /// <summary>Whether <paramref name="text"/> holds any right-to-left letter.</summary>
        internal static bool HasRtl(string? text) => !string.IsNullOrEmpty(text) && text.Any(IsRtlLetter);

        /// <summary>Right-to-left and other letters in the text of <paramref name="html"/>, formulas left out.</summary>
        internal static (int Rtl, int Ltr) Count(string? html)
        {
            if (string.IsNullOrWhiteSpace(html))
            {
                return (0, 0);
            }

            var text = WebUtility.HtmlDecode(TagRegex().Replace(FormulaRegex().Replace(html, " "), " "));
            int rtl = 0, ltr = 0;
            foreach (var c in text)
            {
                if (IsRtlLetter(c))
                {
                    rtl++;
                }
                else if (char.IsLetter(c))
                {
                    ltr++;
                }
            }

            return (rtl, ltr);
        }

        /// <summary>Hebrew, Arabic (with its Persian and Urdu letters), Syriac, Thaana, N'Ko and the Arabic presentation forms.</summary>
        internal static bool IsRtlLetter(char c) => (c is (>= '\u0590' and <= '\u08FF') or (>= '\uFB1D' and <= '\uFDFF') or (>= '\uFE70' and <= '\uFEFF'))
            && char.IsLetter(c);

        // A formula: the editor's math-tex span, or TeX between \( \), \[ \] or $ $.
        [GeneratedRegex(@"<span[^>]*class=""[^""]*math-tex[^""]*""[^>]*>.*?</span>|\\\(.*?\\\)|\\\[.*?\\\]|\$[^$]*\$", RegexOptions.Singleline | RegexOptions.IgnoreCase, 1000)]
        private static partial Regex FormulaRegex();

        [GeneratedRegex("<[^>]*>", RegexOptions.None, 1000)]
        private static partial Regex TagRegex();
    }
}
