namespace GamaEdtech.Test.Curriculum
{
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Entity.Curriculum;
    using GamaEdtech.Domain.Enumeration;

    using TestApplicationDBContext = GamaEdtech.Test.Application.ExamAnalysisServiceTests.TestApplicationDBContext;

    // A small curriculum: Cambridge (IGCSE with Physics 0625 in two units, and "Shared") and GAMA, the master board (High
    // School Physics), a GAMA - Cambridge topic link, Cambridge's sessions, filters and SEO, two papers (Paper 4 variant 2
    // in May/June 2023 with an insert, and a worksheet) and a school teaching Cambridge. The rows the curriculum copy made
    // from the old lookup lists, written directly since the copy was removed (2026-12-03).
    internal static class CurriculumTestData
    {
        private const string CambridgePaperSeoTitle = "[{board} ][{qualification} ]{title} past paper {code} || [{board} ][{qualification} ]{title} past paper";

        private const string CambridgePaperSeoDescription = "Download {code} Cambridge {qualification} {subject} {syllabusCode}/{paperVariant} Paper {paper} {series} {year} past paper. In this page you can find {files} pdfs available for your upcoming exam series preparation. || Download Cambridge {qualification} {subject} {syllabusCode}/{paperVariant} {series} {year} question paper(QP) with mark scheme (MS) pdf. Access paper {paper}, {code} question paper pdf with answers for your upcoming exam series preparation. || Download [{board} ][{qualification} ]{title} past paper with mark scheme (MS). Access a full collection of past papers for study, revision, and exam practice.";

        internal static void Seed(TestApplicationDBContext context)
        {
            var now = DateTimeOffset.UtcNow;
            context.Set<CurriculumBoard>().AddRange(
                new CurriculumBoard { Id = 1, LegacyId = 6627, Slug = "cambridge", Name = "Cambridge", ShortName = "CIE", IsDefault = true, IsEnabled = true, ListOrder = 0, CodeTemplate = "{syllabusCode}/{paperVariant}/{seriesCode}/{yy}", CreationDate = now },
                new CurriculumBoard { Id = 2, LegacyId = 7131, Slug = "gama", Name = "GAMA", ShortName = "GAMA", IsMaster = true, IsEnabled = true, ListOrder = 5, CreationDate = now });
            context.Set<CurriculumQualification>().AddRange(
                new CurriculumQualification { Id = 1, LegacyId = 7132, BoardId = 2, Slug = "high-school", Name = "High School", ListOrder = 1, CreationDate = now },
                new CurriculumQualification { Id = 2, LegacyId = 22, BoardId = 1, Slug = "igcse", Name = "IGCSE", ListOrder = 2, CreationDate = now },
                new CurriculumQualification { Id = 3, LegacyId = 99, BoardId = 1, Slug = "shared", Name = "Shared", ListOrder = 9, CreationDate = now });
            string[] subjects = ["Biology", "Chemistry", "Physics", "Geology", "Mathematics", "Further Mathematics", "Statistics", "Decision Mathematics"];
            context.Set<CurriculumSubject>().AddRange(subjects.Select((t, i) => new CurriculumSubject { Id = i + 1, Slug = t.ToLowerInvariant().Replace(' ', '-'), Name = t, ListOrder = i }));
            context.Set<CurriculumSyllabus>().AddRange(
                new CurriculumSyllabus { Id = 1, LegacyId = 2195, QualificationId = 2, SubjectId = 3, Code = "0625", Slug = "0625-physics", Name = "Physics", ListOrder = 1, CreationDate = now },
                new CurriculumSyllabus { Id = 2, LegacyId = 7133, QualificationId = 1, SubjectId = 3, Slug = "physics", Name = "Physics", ListOrder = 1, CreationDate = now });
            context.Set<CurriculumTopic>().AddRange(
                new CurriculumTopic { Id = 1, LegacyId = 10, SyllabusId = 1, Name = "Unit 1", IsUnit = true, ListOrder = 1, CreationDate = now },
                new CurriculumTopic { Id = 2, LegacyId = 20, SyllabusId = 2, Name = "Mechanics", IsUnit = true, ListOrder = 1, CreationDate = now },
                new CurriculumTopic { Id = 3, LegacyId = 11, SyllabusId = 1, ParentTopicId = 1, Name = "Chapter 1", ListOrder = 2, CreationDate = now },
                new CurriculumTopic { Id = 4, LegacyId = 21, SyllabusId = 2, ParentTopicId = 2, Name = "Motion", ListOrder = 2, CreationDate = now },
                new CurriculumTopic { Id = 5, LegacyId = 12, SyllabusId = 1, ParentTopicId = 1, Name = "Chapter 2", ListOrder = 3, CreationDate = now },
                new CurriculumTopic { Id = 6, LegacyId = 13, SyllabusId = 1, Name = "Unit 2", IsUnit = true, ListOrder = 4, CreationDate = now },
                new CurriculumTopic { Id = 7, LegacyId = 14, SyllabusId = 1, ParentTopicId = 6, Name = "Chapter 3", ListOrder = 5, CreationDate = now });
            _ = context.Set<CurriculumTopicLink>().Add(new() { Id = 1, MasterTopicId = 4, TopicId = 3, Kind = CurriculumLinkKind.Exact, CreationDate = now });
            _ = context.Set<CurriculumPaper>().Add(new() { Id = 1, LegacyId = 6920, SyllabusId = 1, Name = "Paper 4", ShortLabel = "4", ListOrder = 4 });
            _ = context.Set<CurriculumResourceType>().Add(new() { Id = 1, LegacyId = 310, Slug = "worksheets", Name = "Worksheets", ListOrder = 0 });
            context.Set<CurriculumDocumentType>().AddRange(
                new CurriculumDocumentType { Id = 1, Code = "qp", Name = "Question paper", ShortLabel = "QP", ListOrder = -3 },
                new CurriculumDocumentType { Id = 2, Code = "qpw", Name = "Question paper (Word)", ShortLabel = "QP (Word)", ListOrder = -2 },
                new CurriculumDocumentType { Id = 3, Code = "ms", Name = "Mark scheme", ShortLabel = "MS", ListOrder = -1 },
                new CurriculumDocumentType { Id = 4, LegacyId = 6351, Code = "in", Name = "Insert", ShortLabel = "IN", ListOrder = 1 });
            _ = context.Set<CurriculumVariantKind>().Add(new() { Id = 1, BoardId = 1, Key = "variant", Label = "Variant", ListOrder = 0 });
            _ = context.Set<CurriculumVariantOption>().Add(new() { Id = 1, LegacyId = 7815, VariantKindId = 1, Label = "2", Code = "2", ListOrder = 3 });
            context.Set<CurriculumSeriesType>().AddRange(
                new CurriculumSeriesType { Id = 1, BoardId = 1, QualificationId = 2, Name = "March", Code = "F/M", SeoName = "February March", FileCode = "m", Months = "3", ListOrder = 0 },
                new CurriculumSeriesType { Id = 2, BoardId = 1, QualificationId = 2, Name = "May/Jun", Code = "M/J", SeoName = "May June", FileCode = "s", Months = "6", ListOrder = 1 },
                new CurriculumSeriesType { Id = 3, BoardId = 1, QualificationId = 2, Name = "Oct/Nov", Code = "O/N", SeoName = "October November", FileCode = "w", Months = "11", ListOrder = 2 });
            (string Key, string Label, CurriculumFilterStyle Style)[] filters = [("level", "Level", CurriculumFilterStyle.Select), ("subject", "Subject", CurriculumFilterStyle.Select),
                ("year", "Year", CurriculumFilterStyle.Select), ("series", "Session", CurriculumFilterStyle.Chips), ("paper", "Paper", CurriculumFilterStyle.Chips),
                ("variant.variant", "Variant", CurriculumFilterStyle.Chips)];
            var filterId = 0;
            foreach (var board in new[] { 1, 2 })
            {
                // GAMA has no variants.
                foreach (var (filter, order) in filters.Take(board == 1 ? 6 : 5).Select((t, i) => (t, i)))
                {
                    _ = context.Set<CurriculumBoardFilter>().Add(new() { Id = ++filterId, BoardId = board, Key = filter.Key, Label = filter.Label, Style = filter.Style, ListOrder = order, IsEnabled = true });
                }
            }

            context.Set<CurriculumSeoTemplate>().AddRange(
                new CurriculumSeoTemplate { Id = 1, BoardId = 1, Page = CurriculumSeoPage.PastPaper, TitleTemplate = CambridgePaperSeoTitle, DescriptionTemplate = CambridgePaperSeoDescription },
                new CurriculumSeoTemplate
                {
                    Id = 2,
                    BoardId = 2,
                    Page = CurriculumSeoPage.Tutorial,
                    TitleTemplate = "{title}",
                    DescriptionTemplate = "Learn {title} with step-by-step explanations and examples from the {qualification} {board} curriculum. || Learn {title} with step-by-step explanations and examples.",
                });
            _ = context.Set<School>().Add(new School { Id = 5, Name = "Al-Noor", CreationDate = now, CreationUserId = 1 });
            _ = context.Set<SchoolQualification>().Add(new() { Id = 1, SchoolId = 5, BoardId = 1, CreationDate = now });
            _ = context.SaveChanges();

            context.Set<PastPaper>().AddRange(
                new PastPaper
                {
                    Id = 1,
                    Title = "Physics (0625) Paper 4",
                    PlaceInput = new(6627, 22, 2195, 6920, 7815),
                    TopicsInput = new("10+11"),
                    EduMonth = 6,
                    EduYear = 2023,
                    IsPaper = true,
                    Status = PastPaperStatus.Confirmed,
                    CreationDate = now,
                    SyncDate = now,
                    Files = [
                        new() { Kind = PastPaperFileKind.Question, Path = "q.pdf", Extension = "pdf" },
                        new() { Kind = PastPaperFileKind.Answer, Path = "a.pdf", Extension = "pdf" },
                        new() { Kind = PastPaperFileKind.Extra, Path = "i.pdf", TypeInput = new(6351), Extension = "pdf" },
                    ],
                },
                new PastPaper { Id = 2, Title = "Worksheet", PlaceInput = new(6627, 22, 2195, 310, 7813), CreationDate = now, SyncDate = now });
            _ = context.SaveChanges();
            context.ChangeTracker.Clear();
        }
    }
}
