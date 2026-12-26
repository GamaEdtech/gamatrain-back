namespace GamaEdtech.Test.Curriculum
{
    using GamaEdtech.Data.Dto.Curriculum;
    using GamaEdtech.Domain.Enumeration;

    using Xunit;

    // The SEO templates write what the website wrote before they moved to the backend (useSearchMetadata, useCambridgeSeo,
    // the exam and tutorial pages), and the template syntax behaves: optional parts, alternatives, no gaps.
    public sealed class CurriculumTemplateTests
    {
        private static CurriculumSeoText Default(CurriculumSeoPage page) => CurriculumSeoDefaults.All.Single(t => t.Page == page);

        [Fact]
        public void AListTitleNamesTheChosenFiltersAndFallsBackWithoutABoard()
        {
            var template = Default(CurriculumSeoPage.PastPaperList);
            Assert.Equal("Cambridge IGCSE Mathematics (0580) 2024 Past Papers", CurriculumTemplate.Render(template.Title, new Dictionary<string, string?>
            {
                ["board"] = "Cambridge",
                ["qualification"] = "IGCSE",
                ["subject"] = "Mathematics (0580)",
                ["year"] = "2024",
            }));
            Assert.Equal("Download list of Cambridge IGCSE Past Papers. Includes mark scheme for exam preparation.", CurriculumTemplate.Render(template.Description,
                new Dictionary<string, string?> { ["board"] = "Cambridge", ["qualification"] = "IGCSE" }));

            Assert.Equal("Educational Resources | K12 Education Papers and Materials", CurriculumTemplate.Render(template.Title, new Dictionary<string, string?>()));
        }

        [Fact]
        public void APaperWithoutFilesOrCodeStillHasTexts()
        {
            Dictionary<string, string?> values = new() { ["board"] = "Cambridge", ["qualification"] = "IGCSE", ["name"] = "Mathematics (0580) Paper 4" };
            foreach (var text in new[] { CurriculumSeoDefaults.CambridgePastPaper, Default(CurriculumSeoPage.PastPaper) })
            {
                Assert.Equal("Cambridge IGCSE Mathematics (0580) Paper 4 past paper", CurriculumTemplate.Render(text.Title, values));
                Assert.Equal("Cambridge IGCSE Mathematics (0580) Paper 4 past paper for study, revision and exam practice.", CurriculumTemplate.Render(text.Description, values));
            }

            values["name"] = "Physics WPH14/01 January 2025";
            values["board"] = "Edexcel";
            values["qualification"] = "IAL";
            values["fileTags"] = "QP & MS";
            Assert.Equal("Physics WPH14/01 January 2025 QP & MS – Edexcel IAL", CurriculumTemplate.Render(Default(CurriculumSeoPage.PastPaper).Title, values));
        }

        [Theory]
        [InlineData("Biology 9700,42  Oct Nov 2024", true, "Biology 9700/42 Oct Nov 2024")]
        [InlineData("Combined Science (A) J250,03 Foundation June 2018", true, "Combined Science (A) J250/03 Foundation June 2018")]
        [InlineData("Mathematics 4MA1/2F with Mark Scheme pdf", false, "Mathematics 4MA1/2F pdf")]
        [InlineData("Checkpoint English 0861/01 March 2026 | Insert & mark scheme download pdf", true, "Checkpoint English 0861/01 March 2026 | Insert & mark scheme download pdf")]
        [InlineData("Checkpoint English 0861/01 March 2026 | Insert & mark scheme download pdf", false, "Checkpoint English 0861/01 March 2026 | Insert download pdf")]
        [InlineData("18th Physics Olympiad (Jena, 1987)", false, "18th Physics Olympiad (Jena, 1987)")]
        [InlineData(" ", true, null)]
        public void APaperNameLosesItsSlipsAndFalsePromises(string title, bool hasAnswers, string? expected) =>
            Assert.Equal(expected, PaperSeoText.Name(title, hasAnswers));

        [Fact]
        public void APapersFilesAreNamedOnce()
        {
            PaperSeoFiles all = new(true, true, false, ["sf", "in"], ["sound file (SF)", "insert"]);
            Assert.Equal("QP & MS + Insert", PaperSeoText.FileTags("Physics 0625/42", all));
            Assert.Equal("question paper, mark scheme, sound file and insert", PaperSeoText.FileWords(all));

            PaperSeoFiles inside = new(true, false, true, [], []);
            Assert.Equal("QP with Answers", PaperSeoText.FileTags("Physics January 2024 Paper 1", inside));
            Assert.Equal("question paper with answers", PaperSeoText.FileWords(inside));

            PaperSeoFiles none = new(false, false, false, [], []);
            Assert.Null(PaperSeoText.FileTags("Physics", none));
            Assert.Null(PaperSeoText.FileWords(none));

            // The title says it already.
            Assert.Null(PaperSeoText.FileTags("Checkpoint English 0861/01 March 2026 | Insert & mark scheme download pdf", all));
            Assert.Null(PaperSeoText.FileTags("History (0470) Cold War Revision Note", inside));
        }

        [Fact]
        public void ExamTextsMatchTheWebsite()
        {
            var exam = Default(CurriculumSeoPage.Exam);
            Dictionary<string, string?> values = new()
            {
                ["subject"] = "Biology 0610/12 May June 2024",
                ["kind"] = "Past Paper",
                ["format"] = "Free Online Test with Answers",
                ["facts"] = "40 questions, 45 min",
                ["cta"] = "Take it free online for your score, rank and the correct answers.",
            };
            Assert.Equal("Biology 0610/12 May June 2024 Past Paper – Free Online Test with Answers", CurriculumTemplate.Render(exam.Title, values));
            Assert.Equal(
                "Biology 0610/12 May June 2024 Past Paper: 40 questions, 45 min. Take it free online for your score, rank and the correct answers. PDF, Word and PowerPoint too.",
                CurriculumTemplate.Render(exam.Description, values));

            // A practice quiz with no facts drops the kind and the colon.
            values["kind"] = null;
            values["facts"] = null;
            Assert.Equal("Biology 0610/12 May June 2024. Take it free online for your score, rank and the correct answers. PDF, Word and PowerPoint too.",
                CurriculumTemplate.Render(exam.Description, values));
        }

        [Fact]
        public void GamaTutorialsUseTheirOwnTitle()
        {
            Dictionary<string, string?> values = new() { ["board"] = "GAMA", ["qualification"] = "Grade 10", ["title"] = "Differentiation" };
            Assert.Equal("Differentiation", CurriculumTemplate.Render(CurriculumSeoDefaults.GamaTutorial.Title, values));
            Assert.Equal("GAMA Grade 10 Differentiation", CurriculumTemplate.Render(Default(CurriculumSeoPage.Tutorial).Title, values));
            Assert.Equal("Learn Differentiation with step-by-step explanations and examples from the Grade 10 GAMA curriculum.",
                CurriculumTemplate.Render(Default(CurriculumSeoPage.Tutorial).Description, values));
        }

        [Fact]
        public void TheSyntaxDropsEmptyPartsAndUsesTheFirstCompleteAlternative()
        {
            Dictionary<string, string?> values = new() { ["a"] = "A", ["empty"] = " " };
            Assert.Equal("A", CurriculumTemplate.Render("{a}[ {empty}]", values));
            Assert.Equal("A.", CurriculumTemplate.Render("{a} [{empty}] .", values));
            Assert.Equal("fallback", CurriculumTemplate.Render("{empty} x || {missing} || fallback", values));
            Assert.Null(CurriculumTemplate.Render("{missing}", values));
            Assert.Equal("[A", CurriculumTemplate.Render("[{a}", values));
            Assert.Equal(new HashSet<string> { "a", "b" }, CurriculumTemplate.Placeholders("{a} [{b}] || {a}"));
        }

        [Fact]
        public void ARepeatedPhraseIsSaidOnce()
        {
            Dictionary<string, string?> values = new() { ["board"] = "Cambridge", ["qualification"] = "IGCSE", ["name"] = "Cambridge IGCSE Physics 0625" };
            Assert.Equal("Cambridge IGCSE Physics 0625 past paper", CurriculumTemplate.Render(Default(CurriculumSeoPage.PastPaper).Title, values));
            Assert.Equal("Paper 1 paper", CurriculumTemplate.Render("{a} {a} paper", new Dictionary<string, string?> { ["a"] = "Paper 1" }));
        }

        [Fact]
        public void TheLandingPagesFitSearchResults()
        {
            Dictionary<string, string?> values = new()
            {
                ["board"] = "Cambridge",
                ["qualification"] = "IGCSE",
                ["subject"] = "Mathematics",
                ["syllabusCode"] = "0580",
                ["yearFrom"] = "2013",
                ["yearTo"] = "2025",
                ["qualifications"] = "IGCSE, O Level and AS & A Level",
                ["city"] = "Lahore",
            };
            foreach (var page in new[] { CurriculumSeoPage.BoardPage, CurriculumSeoPage.QualificationPage, CurriculumSeoPage.SyllabusPage })
            {
                var text = Default(page);
                Assert.Empty(CurriculumTemplate.Warnings(CurriculumTemplate.Render(text.Title, values), CurriculumTemplate.Render(text.Description, values)));
            }

            Assert.Equal(["titleLong", "descriptionShort"], CurriculumTemplate.Warnings(new string('t', 61), "short"));
        }

        [Fact]
        public void ALongDescriptionIsCutAtAWord()
        {
            var cut = CurriculumTemplate.Cut(string.Join(' ', Enumerable.Repeat("word,", 60)), 30);
            Assert.Equal("word, word, word, word…", cut);
            Assert.True(cut.Length <= 30);
            Assert.Equal("short", CurriculumTemplate.Cut("short", 30));
        }
    }
}
