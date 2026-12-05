using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GamaEdtech.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class DropLookupLists : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // New curriculum rows' old ids come from a sequence (CurriculumLegacyIdAssigner) that starts above every id the
            // lookup lists and the curriculum ever gave, so an id is never used twice. Made before the lookup list is dropped.
            migrationBuilder.Sql("""
                IF NOT EXISTS (SELECT 1 FROM sys.sequences WHERE [name] = N'CurriculumLegacyIds')
                BEGIN
                    DECLARE @start int = 1 + (SELECT MAX(v) FROM (VALUES
                        ((SELECT MAX([Id]) FROM [LegacyTaxonomyItems])),
                        ((SELECT MAX([LegacyId]) FROM [CurriculumBoards])),
                        ((SELECT MAX([LegacyId]) FROM [CurriculumQualifications])),
                        ((SELECT MAX([LegacyId]) FROM [CurriculumSyllabus])),
                        ((SELECT MAX([LegacyId]) FROM [CurriculumTopics])),
                        ((SELECT MAX([LegacyId]) FROM [CurriculumPapers])),
                        ((SELECT MAX([LegacyId]) FROM [CurriculumResourceTypes])),
                        ((SELECT MAX([LegacyId]) FROM [CurriculumDocumentTypes])),
                        ((SELECT MAX([LegacyId]) FROM [CurriculumVariantOptions])),
                        ((SELECT MAX([LegacyId]) FROM [CurriculumExamTypes])),
                        (0)) AS x(v));
                    DECLARE @sql nvarchar(400) = N'CREATE SEQUENCE [dbo].[CurriculumLegacyIds] AS int START WITH ' + CAST(@start AS nvarchar(20)) + N' INCREMENT BY 1 NO CACHE';
                    EXEC sp_executesql @sql;
                END
                """);

            // A copy of everything dropped, so nothing is lost: the old lookup lists, the copy's issues, the native board lists
            // and the content's old id columns. Remove the Backup_*_20261203 tables once nothing is missed.
            foreach (var table in new[]
            {
                "LegacyTaxonomyItems", "LegacyTaxonomyItemParents", "LegacyTaxonomyRelations", "CurriculumCopyIssues", "Boards", "SchoolBoards",
                "Grades", "Subjects", "Topics", "SubjectGrades", "SubjectTopics", "Questions",
            })
            {
                migrationBuilder.Sql($"IF OBJECT_ID(N'[dbo].[Backup_{table}_20261203]') IS NULL SELECT * INTO [dbo].[Backup_{table}_20261203] FROM [dbo].[{table}];");
            }

            foreach (var (table, columns) in new[]
            {
                ("PastPapers", "[CoreBoardId], [CoreGradeId], [CoreSubjectId], [CoreCourseId], [CoreTopicIds], [CorePaperTypeId], [Variant], [CurriculumLinkDate]"),
                ("PastPaperFiles", "[CoreTypeId]"),
                ("Tutorials", "[CoreBoardId], [CoreGradeId], [CoreSubjectId], [CoreCourseId], [CoreTopicIds], [CurriculumLinkDate]"),
                ("Exams", "[CoreBoardId], [CoreGradeId], [CoreSubjectId], [CoreCourseId], [CoreTopicIds], [CoreExamTypeId], [CurriculumLinkDate]"),
                ("ExamQuestions", "[CoreBoardId], [CoreGradeId], [CoreSubjectId], [CoreCourseId], [CoreTopicIds]"),
                ("SchoolQualifications", "[LegacySchoolBoardId]"),
                ("CurriculumTopicLinks", "[LegacyRelationId]"),
            })
            {
                migrationBuilder.Sql($"IF OBJECT_ID(N'[dbo].[Backup_{table}_Lookups_20261203]') IS NULL SELECT [Id], {columns} INTO [dbo].[Backup_{table}_Lookups_20261203] FROM [dbo].[{table}];");
            }

            migrationBuilder.DropTable(
                name: "CurriculumCopyIssues");

            migrationBuilder.DropTable(
                name: "LegacyTaxonomyItemParents");

            migrationBuilder.DropTable(
                name: "LegacyTaxonomyRelations");

            migrationBuilder.DropTable(
                name: "Questions");

            migrationBuilder.DropTable(
                name: "SchoolBoards");

            migrationBuilder.DropTable(
                name: "SubjectGrades");

            migrationBuilder.DropTable(
                name: "SubjectTopics");

            migrationBuilder.DropTable(
                name: "LegacyTaxonomyItems");

            migrationBuilder.DropTable(
                name: "Grades");

            migrationBuilder.DropTable(
                name: "Subjects");

            migrationBuilder.DropTable(
                name: "Topics");

            migrationBuilder.DropTable(
                name: "Boards");

            migrationBuilder.DropIndex(
                name: "IX_Tutorials_CoreBoardId_CoreGradeId_Status",
                table: "Tutorials");

            migrationBuilder.DropIndex(
                name: "IX_Tutorials_CoreSubjectId_Status",
                table: "Tutorials");

            migrationBuilder.DropIndex(
                name: "IX_Tutorials_CurriculumBoardId",
                table: "Tutorials");

            migrationBuilder.DropIndex(
                name: "IX_Tutorials_CurriculumLinkDate",
                table: "Tutorials");

            migrationBuilder.DropIndex(
                name: "IX_SchoolQualifications_LegacySchoolBoardId",
                table: "SchoolQualifications");

            migrationBuilder.DropIndex(
                name: "IX_PastPapers_CoreBoardId_CoreGradeId_Status_IsDeleted",
                table: "PastPapers");

            migrationBuilder.DropIndex(
                name: "IX_PastPapers_CoreSubjectId_Status_IsDeleted",
                table: "PastPapers");

            migrationBuilder.DropIndex(
                name: "IX_PastPapers_CurriculumBoardId",
                table: "PastPapers");

            migrationBuilder.DropIndex(
                name: "IX_PastPapers_CurriculumLinkDate",
                table: "PastPapers");

            migrationBuilder.DropIndex(
                name: "IX_Exams_CoreBoardId_CoreGradeId_Status",
                table: "Exams");

            migrationBuilder.DropIndex(
                name: "IX_Exams_CoreSubjectId_Status",
                table: "Exams");

            migrationBuilder.DropIndex(
                name: "IX_Exams_CurriculumBoardId",
                table: "Exams");

            migrationBuilder.DropIndex(
                name: "IX_Exams_CurriculumLinkDate",
                table: "Exams");

            migrationBuilder.DropIndex(
                name: "IX_ExamQuestions_CoreSubjectId_Status",
                table: "ExamQuestions");

            migrationBuilder.DropIndex(
                name: "IX_CurriculumTopicLinks_LegacyRelationId",
                table: "CurriculumTopicLinks");

            migrationBuilder.DropColumn(
                name: "CoreBoardId",
                table: "Tutorials");

            migrationBuilder.DropColumn(
                name: "CoreCourseId",
                table: "Tutorials");

            migrationBuilder.DropColumn(
                name: "CoreGradeId",
                table: "Tutorials");

            migrationBuilder.DropColumn(
                name: "CoreSubjectId",
                table: "Tutorials");

            migrationBuilder.DropColumn(
                name: "CoreTopicIds",
                table: "Tutorials");

            migrationBuilder.DropColumn(
                name: "CurriculumLinkDate",
                table: "Tutorials");

            migrationBuilder.DropColumn(
                name: "LegacySchoolBoardId",
                table: "SchoolQualifications");

            migrationBuilder.DropColumn(
                name: "CoreBoardId",
                table: "PastPapers");

            migrationBuilder.DropColumn(
                name: "CoreCourseId",
                table: "PastPapers");

            migrationBuilder.DropColumn(
                name: "CoreGradeId",
                table: "PastPapers");

            migrationBuilder.DropColumn(
                name: "CorePaperTypeId",
                table: "PastPapers");

            migrationBuilder.DropColumn(
                name: "CoreSubjectId",
                table: "PastPapers");

            migrationBuilder.DropColumn(
                name: "CoreTopicIds",
                table: "PastPapers");

            migrationBuilder.DropColumn(
                name: "CurriculumLinkDate",
                table: "PastPapers");

            migrationBuilder.DropColumn(
                name: "Variant",
                table: "PastPapers");

            migrationBuilder.DropColumn(
                name: "CoreTypeId",
                table: "PastPaperFiles");

            migrationBuilder.DropColumn(
                name: "CoreBoardId",
                table: "Exams");

            migrationBuilder.DropColumn(
                name: "CoreCourseId",
                table: "Exams");

            migrationBuilder.DropColumn(
                name: "CoreExamTypeId",
                table: "Exams");

            migrationBuilder.DropColumn(
                name: "CoreGradeId",
                table: "Exams");

            migrationBuilder.DropColumn(
                name: "CoreSubjectId",
                table: "Exams");

            migrationBuilder.DropColumn(
                name: "CoreTopicIds",
                table: "Exams");

            migrationBuilder.DropColumn(
                name: "CurriculumLinkDate",
                table: "Exams");

            migrationBuilder.DropColumn(
                name: "CoreBoardId",
                table: "ExamQuestions");

            migrationBuilder.DropColumn(
                name: "CoreCourseId",
                table: "ExamQuestions");

            migrationBuilder.DropColumn(
                name: "CoreGradeId",
                table: "ExamQuestions");

            migrationBuilder.DropColumn(
                name: "CoreSubjectId",
                table: "ExamQuestions");

            migrationBuilder.DropColumn(
                name: "CoreTopicIds",
                table: "ExamQuestions");

            migrationBuilder.DropColumn(
                name: "LegacyRelationId",
                table: "CurriculumTopicLinks");

            migrationBuilder.CreateIndex(
                name: "IX_Tutorials_CurriculumBoardId_CurriculumQualificationId_Status",
                table: "Tutorials",
                columns: new[] { "CurriculumBoardId", "CurriculumQualificationId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_PastPapers_CurriculumBoardId_CurriculumQualificationId_Status_IsDeleted",
                table: "PastPapers",
                columns: new[] { "CurriculumBoardId", "CurriculumQualificationId", "Status", "IsDeleted" });

            migrationBuilder.CreateIndex(
                name: "IX_Exams_CurriculumBoardId_CurriculumQualificationId_Status",
                table: "Exams",
                columns: new[] { "CurriculumBoardId", "CurriculumQualificationId", "Status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Tutorials_CurriculumBoardId_CurriculumQualificationId_Status",
                table: "Tutorials");

            migrationBuilder.DropIndex(
                name: "IX_PastPapers_CurriculumBoardId_CurriculumQualificationId_Status_IsDeleted",
                table: "PastPapers");

            migrationBuilder.DropIndex(
                name: "IX_Exams_CurriculumBoardId_CurriculumQualificationId_Status",
                table: "Exams");

            migrationBuilder.AddColumn<int>(
                name: "CoreBoardId",
                table: "Tutorials",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CoreCourseId",
                table: "Tutorials",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CoreGradeId",
                table: "Tutorials",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CoreSubjectId",
                table: "Tutorials",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CoreTopicIds",
                table: "Tutorials",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CurriculumLinkDate",
                table: "Tutorials",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "LegacySchoolBoardId",
                table: "SchoolQualifications",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CoreBoardId",
                table: "PastPapers",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "CoreCourseId",
                table: "PastPapers",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CoreGradeId",
                table: "PastPapers",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "CorePaperTypeId",
                table: "PastPapers",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CoreSubjectId",
                table: "PastPapers",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "CoreTopicIds",
                table: "PastPapers",
                type: "varchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CurriculumLinkDate",
                table: "PastPapers",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<short>(
                name: "Variant",
                table: "PastPapers",
                type: "smallint",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CoreTypeId",
                table: "PastPaperFiles",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CoreBoardId",
                table: "Exams",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CoreCourseId",
                table: "Exams",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CoreExamTypeId",
                table: "Exams",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CoreGradeId",
                table: "Exams",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CoreSubjectId",
                table: "Exams",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CoreTopicIds",
                table: "Exams",
                type: "varchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CurriculumLinkDate",
                table: "Exams",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CoreBoardId",
                table: "ExamQuestions",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CoreCourseId",
                table: "ExamQuestions",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CoreGradeId",
                table: "ExamQuestions",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CoreSubjectId",
                table: "ExamQuestions",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CoreTopicIds",
                table: "ExamQuestions",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "LegacyRelationId",
                table: "CurriculumTopicLinks",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Boards",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CreationUserId = table.Column<long>(type: "bigint", nullable: false),
                    LastModifyUserId = table.Column<long>(type: "bigint", nullable: true),
                    Code = table.Column<int>(type: "int", nullable: true),
                    CreationDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Description = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Icon = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    LastModifyDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Boards", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Boards_ApplicationUsers_CreationUserId",
                        column: x => x.CreationUserId,
                        principalTable: "ApplicationUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Boards_ApplicationUsers_LastModifyUserId",
                        column: x => x.LastModifyUserId,
                        principalTable: "ApplicationUsers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "CurriculumCopyIssues",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CreationDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Kind = table.Column<string>(type: "varchar(30)", maxLength: 30, nullable: false),
                    Message = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    SourceId = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CurriculumCopyIssues", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "LegacyTaxonomyItems",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    IsPaper = table.Column<bool>(type: "bit", nullable: true),
                    IsSeason = table.Column<bool>(type: "bit", nullable: true),
                    Kind = table.Column<short>(type: "smallint", nullable: false),
                    ListOrder = table.Column<int>(type: "int", nullable: false),
                    Metadata = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Parent = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: true),
                    Parent2 = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: true),
                    Picture = table.Column<string>(type: "varchar(300)", maxLength: 300, nullable: true),
                    SyncDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Title = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LegacyTaxonomyItems", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "LegacyTaxonomyRelations",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    FromId = table.Column<int>(type: "int", nullable: false),
                    SyncDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ToId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LegacyTaxonomyRelations", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Questions",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CreationUserId = table.Column<long>(type: "bigint", nullable: false),
                    LastModifyUserId = table.Column<long>(type: "bigint", nullable: true),
                    Body = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreationDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    LastModifyDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Options = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Questions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Questions_ApplicationUsers_CreationUserId",
                        column: x => x.CreationUserId,
                        principalTable: "ApplicationUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Questions_ApplicationUsers_LastModifyUserId",
                        column: x => x.LastModifyUserId,
                        principalTable: "ApplicationUsers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Subjects",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CreationUserId = table.Column<long>(type: "bigint", nullable: false),
                    LastModifyUserId = table.Column<long>(type: "bigint", nullable: true),
                    CreationDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    LastModifyDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Order = table.Column<int>(type: "int", nullable: false),
                    Title = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Subjects", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Subjects_ApplicationUsers_CreationUserId",
                        column: x => x.CreationUserId,
                        principalTable: "ApplicationUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Subjects_ApplicationUsers_LastModifyUserId",
                        column: x => x.LastModifyUserId,
                        principalTable: "ApplicationUsers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Topics",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CreationUserId = table.Column<long>(type: "bigint", nullable: false),
                    LastModifyUserId = table.Column<long>(type: "bigint", nullable: true),
                    CreationDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    LastModifyDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Order = table.Column<int>(type: "int", nullable: false),
                    Title = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Topics", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Topics_ApplicationUsers_CreationUserId",
                        column: x => x.CreationUserId,
                        principalTable: "ApplicationUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Topics_ApplicationUsers_LastModifyUserId",
                        column: x => x.LastModifyUserId,
                        principalTable: "ApplicationUsers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Grades",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BoardId = table.Column<int>(type: "int", nullable: false),
                    CreationUserId = table.Column<long>(type: "bigint", nullable: false),
                    LastModifyUserId = table.Column<long>(type: "bigint", nullable: true),
                    CreationDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Description = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Icon = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    LastModifyDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Title = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Grades", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Grades_ApplicationUsers_CreationUserId",
                        column: x => x.CreationUserId,
                        principalTable: "ApplicationUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Grades_ApplicationUsers_LastModifyUserId",
                        column: x => x.LastModifyUserId,
                        principalTable: "ApplicationUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Grades_Boards_BoardId",
                        column: x => x.BoardId,
                        principalTable: "Boards",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SchoolBoards",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BoardId = table.Column<int>(type: "int", nullable: false),
                    CreationUserId = table.Column<long>(type: "bigint", nullable: false),
                    SchoolId = table.Column<long>(type: "bigint", nullable: false),
                    CreationDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SchoolBoards", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SchoolBoards_ApplicationUsers_CreationUserId",
                        column: x => x.CreationUserId,
                        principalTable: "ApplicationUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SchoolBoards_Boards_BoardId",
                        column: x => x.BoardId,
                        principalTable: "Boards",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SchoolBoards_Schools_SchoolId",
                        column: x => x.SchoolId,
                        principalTable: "Schools",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "LegacyTaxonomyItemParents",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ItemId = table.Column<int>(type: "int", nullable: false),
                    ParentKey = table.Column<string>(type: "varchar(50)", maxLength: 50, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LegacyTaxonomyItemParents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LegacyTaxonomyItemParents_LegacyTaxonomyItems_ItemId",
                        column: x => x.ItemId,
                        principalTable: "LegacyTaxonomyItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SubjectTopics",
                columns: table => new
                {
                    SubjectId = table.Column<int>(type: "int", nullable: false),
                    TopicId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SubjectTopics", x => new { x.SubjectId, x.TopicId });
                    table.ForeignKey(
                        name: "FK_SubjectTopics_Subjects_SubjectId",
                        column: x => x.SubjectId,
                        principalTable: "Subjects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SubjectTopics_Topics_TopicId",
                        column: x => x.TopicId,
                        principalTable: "Topics",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SubjectGrades",
                columns: table => new
                {
                    GradeId = table.Column<int>(type: "int", nullable: false),
                    SubjectId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SubjectGrades", x => new { x.GradeId, x.SubjectId });
                    table.ForeignKey(
                        name: "FK_SubjectGrades_Grades_GradeId",
                        column: x => x.GradeId,
                        principalTable: "Grades",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SubjectGrades_Subjects_SubjectId",
                        column: x => x.SubjectId,
                        principalTable: "Subjects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Tutorials_CoreBoardId_CoreGradeId_Status",
                table: "Tutorials",
                columns: new[] { "CoreBoardId", "CoreGradeId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_Tutorials_CoreSubjectId_Status",
                table: "Tutorials",
                columns: new[] { "CoreSubjectId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_Tutorials_CurriculumBoardId",
                table: "Tutorials",
                column: "CurriculumBoardId");

            migrationBuilder.CreateIndex(
                name: "IX_Tutorials_CurriculumLinkDate",
                table: "Tutorials",
                column: "CurriculumLinkDate");

            migrationBuilder.CreateIndex(
                name: "IX_SchoolQualifications_LegacySchoolBoardId",
                table: "SchoolQualifications",
                column: "LegacySchoolBoardId",
                unique: true,
                filter: "[LegacySchoolBoardId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PastPapers_CoreBoardId_CoreGradeId_Status_IsDeleted",
                table: "PastPapers",
                columns: new[] { "CoreBoardId", "CoreGradeId", "Status", "IsDeleted" });

            migrationBuilder.CreateIndex(
                name: "IX_PastPapers_CoreSubjectId_Status_IsDeleted",
                table: "PastPapers",
                columns: new[] { "CoreSubjectId", "Status", "IsDeleted" });

            migrationBuilder.CreateIndex(
                name: "IX_PastPapers_CurriculumBoardId",
                table: "PastPapers",
                column: "CurriculumBoardId");

            migrationBuilder.CreateIndex(
                name: "IX_PastPapers_CurriculumLinkDate",
                table: "PastPapers",
                column: "CurriculumLinkDate");

            migrationBuilder.CreateIndex(
                name: "IX_Exams_CoreBoardId_CoreGradeId_Status",
                table: "Exams",
                columns: new[] { "CoreBoardId", "CoreGradeId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_Exams_CoreSubjectId_Status",
                table: "Exams",
                columns: new[] { "CoreSubjectId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_Exams_CurriculumBoardId",
                table: "Exams",
                column: "CurriculumBoardId");

            migrationBuilder.CreateIndex(
                name: "IX_Exams_CurriculumLinkDate",
                table: "Exams",
                column: "CurriculumLinkDate");

            migrationBuilder.CreateIndex(
                name: "IX_ExamQuestions_CoreSubjectId_Status",
                table: "ExamQuestions",
                columns: new[] { "CoreSubjectId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_CurriculumTopicLinks_LegacyRelationId",
                table: "CurriculumTopicLinks",
                column: "LegacyRelationId",
                unique: true,
                filter: "[LegacyRelationId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Boards_Code",
                table: "Boards",
                column: "Code",
                unique: true,
                filter: "[Code] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Boards_CreationUserId",
                table: "Boards",
                column: "CreationUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Boards_LastModifyUserId",
                table: "Boards",
                column: "LastModifyUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CurriculumCopyIssues_Kind_SourceId",
                table: "CurriculumCopyIssues",
                columns: new[] { "Kind", "SourceId" });

            migrationBuilder.CreateIndex(
                name: "IX_Grades_BoardId",
                table: "Grades",
                column: "BoardId");

            migrationBuilder.CreateIndex(
                name: "IX_Grades_CreationUserId",
                table: "Grades",
                column: "CreationUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Grades_LastModifyUserId",
                table: "Grades",
                column: "LastModifyUserId");

            migrationBuilder.CreateIndex(
                name: "IX_LegacyTaxonomyItemParents_ItemId",
                table: "LegacyTaxonomyItemParents",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_LegacyTaxonomyItemParents_ParentKey_ItemId",
                table: "LegacyTaxonomyItemParents",
                columns: new[] { "ParentKey", "ItemId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LegacyTaxonomyItems_Kind_IsDeleted_ListOrder",
                table: "LegacyTaxonomyItems",
                columns: new[] { "Kind", "IsDeleted", "ListOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_Questions_CreationUserId",
                table: "Questions",
                column: "CreationUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Questions_LastModifyUserId",
                table: "Questions",
                column: "LastModifyUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SchoolBoards_BoardId",
                table: "SchoolBoards",
                column: "BoardId");

            migrationBuilder.CreateIndex(
                name: "IX_SchoolBoards_CreationUserId",
                table: "SchoolBoards",
                column: "CreationUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SchoolBoards_SchoolId_BoardId",
                table: "SchoolBoards",
                columns: new[] { "SchoolId", "BoardId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SubjectGrades_SubjectId",
                table: "SubjectGrades",
                column: "SubjectId");

            migrationBuilder.CreateIndex(
                name: "IX_Subjects_CreationUserId",
                table: "Subjects",
                column: "CreationUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Subjects_LastModifyUserId",
                table: "Subjects",
                column: "LastModifyUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SubjectTopics_TopicId",
                table: "SubjectTopics",
                column: "TopicId");

            migrationBuilder.CreateIndex(
                name: "IX_Topics_CreationUserId",
                table: "Topics",
                column: "CreationUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Topics_LastModifyUserId",
                table: "Topics",
                column: "LastModifyUserId");

            // The tables and columns come back empty; their data is in the Backup_*_20261203 tables.
            migrationBuilder.Sql("DROP SEQUENCE IF EXISTS [dbo].[CurriculumLegacyIds];");
        }
    }
}
