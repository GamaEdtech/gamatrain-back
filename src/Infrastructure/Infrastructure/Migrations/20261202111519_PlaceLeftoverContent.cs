using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GamaEdtech.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PlaceLeftoverContent : Migration
    {
        /// <inheritdoc />
        /// <summary>
        /// The last content whose board, grade, subject or paper type has no curriculum row (checked on production on
        /// 2026-12-02), so that every id content uses has one before content moves to real references:
        /// the 9 IB papers go to the IB board the board builder made (its Diploma Programme level and Physics and Biology are
        /// added, keeping the old ids); the 3 Kangaroo papers get a hidden Kangaroo board with their level and subjects; papers
        /// of the deleted "Coursebook" type go to the existing Coursebooks resource type; "End Term" and "Mid Term" become
        /// resource types; the 2 tutorials on a deleted subject keep their board and grade only. What changes is linked again.
        /// Each step runs only where its rows are missing and its content exists. Data only.
        /// </summary>
        protected override void Up(MigrationBuilder migrationBuilder) =>
            migrationBuilder.Sql("""
                SET QUOTED_IDENTIFIER ON;
                DECLARE @now datetimeoffset = SYSUTCDATETIME();

                -- IB: the board builder's board (lookup id 11682) gets the level and subjects the IB papers use.
                DECLARE @ib int = (SELECT [Id] FROM [CurriculumBoards] WHERE [LegacyId] = 11682);
                IF @ib IS NOT NULL AND EXISTS (SELECT 1 FROM [PastPapers] WHERE [CoreBoardId] = 9384)
                BEGIN
                    IF NOT EXISTS (SELECT 1 FROM [CurriculumQualifications] WHERE [LegacyId] = 9389)
                        INSERT INTO [CurriculumQualifications] ([LegacyId], [BoardId], [Slug], [Name], [ListOrder], [CreationDate])
                        VALUES (9389, @ib, 'diploma-programme', N'Diploma Programme', 0, @now);
                    DECLARE @dp int = (SELECT [Id] FROM [CurriculumQualifications] WHERE [LegacyId] = 9389);
                    IF NOT EXISTS (SELECT 1 FROM [CurriculumSyllabus] WHERE [LegacyId] = 9396)
                        INSERT INTO [CurriculumSyllabus] ([LegacyId], [QualificationId], [Slug], [Name], [ListOrder], [CreationDate])
                        VALUES (9396, @dp, 'physics', N'Physics', 0, @now);
                    IF NOT EXISTS (SELECT 1 FROM [CurriculumSyllabus] WHERE [LegacyId] = 9394)
                        INSERT INTO [CurriculumSyllabus] ([LegacyId], [QualificationId], [Slug], [Name], [ListOrder], [CreationDate])
                        VALUES (9394, @dp, 'biology', N'Biology', 1, @now);
                    UPDATE [PastPapers] SET [CoreBoardId] = 11682, [CurriculumLinkDate] = NULL WHERE [CoreBoardId] = 9384;
                END;

                -- Kangaroo: a hidden board with its level and the three competition levels as subjects, keeping the old ids.
                IF EXISTS (SELECT 1 FROM [PastPapers] WHERE [CoreBoardId] = 9228) AND NOT EXISTS (SELECT 1 FROM [CurriculumBoards] WHERE [LegacyId] = 9228)
                BEGIN
                    INSERT INTO [CurriculumBoards] ([LegacyId], [Slug], [Name], [IsMaster], [IsDefault], [IsEnabled], [ListOrder], [CreationDate])
                    VALUES (9228, 'kangaroo', N'Kangaroo', 0, 0, 0, (SELECT ISNULL(MAX([ListOrder]), 0) + 1 FROM [CurriculumBoards]), @now);
                    DECLARE @kb int = SCOPE_IDENTITY();
                    INSERT INTO [CurriculumQualifications] ([LegacyId], [BoardId], [Slug], [Name], [ListOrder], [CreationDate])
                    VALUES (9229, @kb, 'math-kangaroo', N'Math Kangaroo', 0, @now);
                    DECLARE @kq int = SCOPE_IDENTITY();
                    INSERT INTO [CurriculumSyllabus] ([LegacyId], [QualificationId], [Slug], [Name], [ListOrder], [CreationDate])
                    VALUES (9237, @kq, 'benjamin', N'Benjamin (Grades 5-6)', 0, @now),
                           (9238, @kq, 'cadet', N'Cadet (Grades 7-8)', 1, @now),
                           (9239, @kq, 'junior', N'Junior (Grades 9-10)', 2, @now);
                    UPDATE [PastPapers] SET [CurriculumLinkDate] = NULL WHERE [CoreBoardId] = 9228;
                END;

                -- Paper types: Coursebook joins the existing Coursebooks resource type; End Term and Mid Term become resource types.
                IF EXISTS (SELECT 1 FROM [CurriculumResourceTypes] WHERE [LegacyId] = 314)
                    UPDATE [PastPapers] SET [CorePaperTypeId] = 314, [CurriculumLinkDate] = NULL WHERE [CorePaperTypeId] = 9399;
                IF EXISTS (SELECT 1 FROM [PastPapers] WHERE [CorePaperTypeId] = 8071) AND NOT EXISTS (SELECT 1 FROM [CurriculumResourceTypes] WHERE [LegacyId] = 8071)
                    INSERT INTO [CurriculumResourceTypes] ([LegacyId], [Slug], [Name], [ListOrder])
                    VALUES (8071, 'end-term', N'End Term', (SELECT ISNULL(MAX([ListOrder]), 0) + 1 FROM [CurriculumResourceTypes]));
                IF EXISTS (SELECT 1 FROM [PastPapers] WHERE [CorePaperTypeId] = 8072) AND NOT EXISTS (SELECT 1 FROM [CurriculumResourceTypes] WHERE [LegacyId] = 8072)
                    INSERT INTO [CurriculumResourceTypes] ([LegacyId], [Slug], [Name], [ListOrder])
                    VALUES (8072, 'mid-term', N'Mid Term', (SELECT ISNULL(MAX([ListOrder]), 0) + 1 FROM [CurriculumResourceTypes]));

                -- The 2 tutorials on a deleted subject keep their board and grade only.
                UPDATE [Tutorials] SET [CoreSubjectId] = NULL, [CurriculumLinkDate] = NULL WHERE [CoreSubjectId] = 9650;
                """);

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Data only: the rows it adds may since be edited or used; nothing is undone.
        }
    }
}
