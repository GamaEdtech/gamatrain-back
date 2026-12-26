using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GamaEdtech.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class UpdatePaperSeoTemplates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // A paper's title and description by the files it really has (PaperSeoText). Data only, and only where a template is
            // still as it was seeded: one an admin has changed is kept. Literal here so the migration never changes.
            migrationBuilder.Sql("""
                UPDATE [CurriculumSeoTemplates] SET [TitleTemplate] = N'{name} {fileTags}[ – {board} {qualification}] || [{board} ][{qualification} ]{name} past paper'
                WHERE [Page] = 4 AND [BoardId] IS NULL AND [TitleTemplate] = N'[{board} ][{qualification} ]{title} past paper';
                UPDATE [CurriculumSeoTemplates] SET [DescriptionTemplate] = N'[{board} ][{qualification} ]{name} past paper. Download the {fileWords}. || [{board} ][{qualification} ]{name} past paper for study, revision and exam practice.'
                WHERE [Page] = 4 AND [BoardId] IS NULL AND [DescriptionTemplate] = N'Download [{board} ][{qualification} ]{title} past paper with mark scheme (MS). Access a full collection of past papers for study, revision, and exam practice.';
                UPDATE [CurriculumSeoTemplates] SET [TitleTemplate] = N'[{board} ][{qualification} ]{name}'
                WHERE [Page] = 7 AND [BoardId] IS NULL AND [TitleTemplate] = N'[{board} ][{qualification} ]{title}';
                UPDATE [CurriculumSeoTemplates] SET [DescriptionTemplate] = N'Download {name} – {qualification}, {board} curriculum. Ideal for quick revision, practice, and exam prep. || Download {name}. Ideal for quick revision, practice, and exam prep.'
                WHERE [Page] = 7 AND [BoardId] IS NULL AND [DescriptionTemplate] = N'Download {title} – {qualification}, {board} curriculum. Ideal for quick revision, practice, and exam prep. || Download {title}. Ideal for quick revision, practice, and exam prep.';
                UPDATE [CurriculumSeoTemplates] SET [TitleTemplate] = N'{subject} {code} {fileTags} – {series} {year} {board} {qualification} || [{board} ][{qualification} ]{name} past paper {code} || [{board} ][{qualification} ]{name} past paper'
                WHERE [Page] = 4 AND [BoardId] IS NOT NULL AND [TitleTemplate] = N'[{board} ][{qualification} ]{title} past paper {code} || [{board} ][{qualification} ]{title} past paper';
                UPDATE [CurriculumSeoTemplates] SET [DescriptionTemplate] = N'{board} {qualification} {subject} {code}[ Paper {paper}], {series} {year} past paper. Download the {fileWords}. || [{board} ][{qualification} ]{name} past paper. Download the {fileWords}. || [{board} ][{qualification} ]{name} past paper for study, revision and exam practice.'
                WHERE [Page] = 4 AND [BoardId] IS NOT NULL AND [DescriptionTemplate] = N'Download {code} Cambridge {qualification} {subject} {syllabusCode}/{paperVariant} Paper {paper} {series} {year} past paper. In this page you can find {files} pdfs available for your upcoming exam series preparation. || Download Cambridge {qualification} {subject} {syllabusCode}/{paperVariant} {series} {year} question paper(QP) with mark scheme (MS) pdf. Access paper {paper}, {code} question paper pdf with answers for your upcoming exam series preparation. || Download [{board} ][{qualification} ]{title} past paper with mark scheme (MS). Access a full collection of past papers for study, revision, and exam practice.';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE [CurriculumSeoTemplates] SET [TitleTemplate] = N'[{board} ][{qualification} ]{title} past paper'
                WHERE [Page] = 4 AND [BoardId] IS NULL AND [TitleTemplate] = N'{name} {fileTags}[ – {board} {qualification}] || [{board} ][{qualification} ]{name} past paper';
                UPDATE [CurriculumSeoTemplates] SET [DescriptionTemplate] = N'Download [{board} ][{qualification} ]{title} past paper with mark scheme (MS). Access a full collection of past papers for study, revision, and exam practice.'
                WHERE [Page] = 4 AND [BoardId] IS NULL AND [DescriptionTemplate] = N'[{board} ][{qualification} ]{name} past paper. Download the {fileWords}. || [{board} ][{qualification} ]{name} past paper for study, revision and exam practice.';
                UPDATE [CurriculumSeoTemplates] SET [TitleTemplate] = N'[{board} ][{qualification} ]{title}'
                WHERE [Page] = 7 AND [BoardId] IS NULL AND [TitleTemplate] = N'[{board} ][{qualification} ]{name}';
                UPDATE [CurriculumSeoTemplates] SET [DescriptionTemplate] = N'Download {title} – {qualification}, {board} curriculum. Ideal for quick revision, practice, and exam prep. || Download {title}. Ideal for quick revision, practice, and exam prep.'
                WHERE [Page] = 7 AND [BoardId] IS NULL AND [DescriptionTemplate] = N'Download {name} – {qualification}, {board} curriculum. Ideal for quick revision, practice, and exam prep. || Download {name}. Ideal for quick revision, practice, and exam prep.';
                UPDATE [CurriculumSeoTemplates] SET [TitleTemplate] = N'[{board} ][{qualification} ]{title} past paper {code} || [{board} ][{qualification} ]{title} past paper'
                WHERE [Page] = 4 AND [BoardId] IS NOT NULL AND [TitleTemplate] = N'{subject} {code} {fileTags} – {series} {year} {board} {qualification} || [{board} ][{qualification} ]{name} past paper {code} || [{board} ][{qualification} ]{name} past paper';
                UPDATE [CurriculumSeoTemplates] SET [DescriptionTemplate] = N'Download {code} Cambridge {qualification} {subject} {syllabusCode}/{paperVariant} Paper {paper} {series} {year} past paper. In this page you can find {files} pdfs available for your upcoming exam series preparation. || Download Cambridge {qualification} {subject} {syllabusCode}/{paperVariant} {series} {year} question paper(QP) with mark scheme (MS) pdf. Access paper {paper}, {code} question paper pdf with answers for your upcoming exam series preparation. || Download [{board} ][{qualification} ]{title} past paper with mark scheme (MS). Access a full collection of past papers for study, revision, and exam practice.'
                WHERE [Page] = 4 AND [BoardId] IS NOT NULL AND [DescriptionTemplate] = N'{board} {qualification} {subject} {code}[ Paper {paper}], {series} {year} past paper. Download the {fileWords}. || [{board} ][{qualification} ]{name} past paper. Download the {fileWords}. || [{board} ][{qualification} ]{name} past paper for study, revision and exam practice.';
                """);
        }
    }
}
