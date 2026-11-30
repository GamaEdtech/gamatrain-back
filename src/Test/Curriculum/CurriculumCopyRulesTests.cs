namespace GamaEdtech.Test.Curriculum
{
    using GamaEdtech.Data.Dto.Curriculum;
    using GamaEdtech.Data.Dto.Taxonomy;

    using Xunit;

    // How the copy reads gama-api's lookup lists: codes in titles, parents, the flat topic list, sessions, slugs.
    public sealed class CurriculumCopyRulesTests
    {
        [Theory]
        [InlineData("Mathematics (0580)", null, "Mathematics", "0580")]
        [InlineData(" Physics (9702) ", "{\"code\":\"\"}", "Physics", "9702")]
        [InlineData("Biology 1", "{\"code\":\"\"}", "Biology 1", null)]
        [InlineData("Mathematics A (4MA1)", "{\"code\":\"4MA1\"}", "Mathematics A", "4MA1")]
        [InlineData("English (as a second language)", null, "English (as a second language)", null)]
        [InlineData("Chemistry", "not json", "Chemistry", null)]
        public void ASubjectsCodeComesFromItsMetadataOrTitle(string title, string? metadata, string name, string? code) =>
            Assert.Equal((name, code), CurriculumCopyRules.Syllabus(title, metadata));

        [Fact]
        public void ItemsUnderDeletedParentsOnlyAreOrphans()
        {
            // Production, 2026-12-01: the grades of the deleted boards Kangaroo and IB, a subject of a deleted level, the
            // topics of a deleted subject, and a subject with an empty parent.
            CurriculumCopyNode[] items =
            [
                new(6627, LegacyTaxonomyKinds.Board, null, false),
                new(9228, LegacyTaxonomyKinds.Board, null, true),
                new(22, LegacyTaxonomyKinds.Grade, "6627", false),
                new(6640, LegacyTaxonomyKinds.Grade, "6627", true),
                new(9229, LegacyTaxonomyKinds.Grade, "9228", false),
                new(9230, LegacyTaxonomyKinds.Grade, "9228+6627", false),
                new(2204, LegacyTaxonomyKinds.Subject, "0,22", false),
                new(6518, LegacyTaxonomyKinds.Subject, "0,6640", false),
                new(9237, LegacyTaxonomyKinds.Subject, "0,9229", false),
                new(7650, LegacyTaxonomyKinds.Subject, "", false),
                new(4175, LegacyTaxonomyKinds.Subject, "0,22", true),
                new(7151, LegacyTaxonomyKinds.Topic, "2204", false),
                new(5012, LegacyTaxonomyKinds.Topic, "4175", false),
                new(5013, LegacyTaxonomyKinds.Topic, "9237", false),
                new(5014, LegacyTaxonomyKinds.Topic, "4175", true),
            ];

            // A live parent anywhere keeps an item (9230); a deleted item is deleted, not an orphan (6640, 4175, 5014).
            Assert.Equal([5012, 5013, 6518, 7650, 9229, 9237], CurriculumCopyRules.Orphans(items).Order());
        }

        [Fact]
        public void ParentsAreReadAsGamaApiWritesThem()
        {
            Assert.Equal([6627, 6657], CurriculumCopyRules.Parents("6627+6657", false));
            Assert.Equal([22], CurriculumCopyRules.Parents("0,22", true));
            Assert.Equal([22, 23], CurriculumCopyRules.Parents("0,22+0,23+0,22", true));
            Assert.Empty(CurriculumCopyRules.Parents("", false));
            Assert.Empty(CurriculumCopyRules.Parents("x+0", false));
        }

        [Fact]
        public void ChaptersBelongToTheUnitBeforeThem()
        {
            var units = CurriculumCopyRules.TopicUnits(
            [
                new(5, 3, false),
                new(1, 1, false),
                new(2, 2, true),
                new(4, 5, true),
                new(3, 4, false),
                new(6, 6, false),
            ]);

            // Topic 1 comes before any unit, so it stays at the top, as do the units themselves.
            Assert.Null(units[1]);
            Assert.Null(units[2]);
            Assert.Equal(2, units[5]);
            Assert.Equal(2, units[3]);
            Assert.Null(units[4]);
            Assert.Equal(4, units[6]);
        }

        [Fact]
        public void ALevelsSessionsAreTheWebsitesWithCambridgesCodes()
        {
            var igcse = CurriculumCopyRules.Sessions(22, true, []);
            Assert.Equal(["March", "May/Jun", "Oct/Nov"], igcse.Select(t => t.Name));
            Assert.Equal(("M/J", "s", "May June"), (igcse[1].Code, igcse[1].FileCode, igcse[1].SeoName));

            // A level the website had no list for gets one session per month its papers were sat in.
            var other = CurriculumCopyRules.Sessions(99999, false, [11, 6, 6, 0]);
            Assert.Equal(["June", "November"], other.Select(t => t.Name));
            Assert.All(other, t => Assert.Null(t.Code));
        }

        [Fact]
        public void SlugsAreReadableAndUnique()
        {
            Assert.Equal("as-a-level", CurriculumCopyRules.Slug(" AS & A Level", "x"));
            Assert.Equal("9-1-igcse", CurriculumCopyRules.Slug("9–1 IGCSE", "x"));
            Assert.Equal("francais", CurriculumCopyRules.Slug("Français", "x"));
            Assert.Equal("board-1", CurriculumCopyRules.Slug("کنکور", "board-1"));

            HashSet<string> taken = ["igcse"];
            Assert.Equal("igcse-2", CurriculumCopyRules.UniqueSlug("igcse", taken));
            Assert.Equal("igcse-3", CurriculumCopyRules.UniqueSlug("igcse", taken));
        }

        [Fact]
        public void PapersAndFilesGetTheWebsitesShortCodes()
        {
            Assert.Equal("4", CurriculumCopyRules.PaperShortLabel("Paper 4"));
            Assert.Equal("Multiple Choice", CurriculumCopyRules.PaperShortLabel(" Multiple Choice"));
            Assert.Equal(("in", "IN"), CurriculumCopyRules.DocumentCode("Insert"));
            Assert.Equal(("ci", "CI"), CurriculumCopyRules.DocumentCode("Confidental Instructions"));
            Assert.Equal(("solved_paper", null), CurriculumCopyRules.DocumentCode("Solved Paper"));
            Assert.Equal(("doc_3d_model", null), CurriculumCopyRules.DocumentCode("3D model"));
        }
    }
}
