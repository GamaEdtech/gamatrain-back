namespace GamaEdtech.Test.Application
{
    using GamaEdtech.Application.Service;
    using GamaEdtech.Domain.Entity;

    using Microsoft.EntityFrameworkCore;

    using Xunit;

    /// <summary>The shared place filter (<c>CurriculumLinking.InPlace</c>) reads its keys through an interface; this renders it on the
    /// SQL Server provider (no server needed), which the in-memory tests can't, to check it becomes plain column filters.</summary>
    public sealed class CurriculumPlaceFilterSqlTests
    {
        [Fact]
        public void ThePlaceFilterBecomesColumnFiltersOnSqlServer()
        {
            using var db = new SqlServerModel();
            var sql = CurriculumLinking.InPlace(db.Set<ExamQuestion>(), new CurriculumLinking.Place(1, 2, 3, false)).ToQueryString();

            Assert.Contains("[CurriculumBoardId] = @board", sql, StringComparison.Ordinal);
            Assert.Contains("[CurriculumQualificationId] = @level", sql, StringComparison.Ordinal);
            Assert.Contains("[CurriculumSyllabusId] = @syllabus", sql, StringComparison.Ordinal);
        }

        [Fact]
        public void AnUnknownPlaceMatchesNothingAndAnEmptyOneEverything()
        {
            using var db = new SqlServerModel();

            Assert.Contains("WHERE 0 = 1", CurriculumLinking.InPlace(db.Set<ExamQuestion>(), new CurriculumLinking.Place(1, null, null, true)).ToQueryString(), StringComparison.Ordinal);
            Assert.DoesNotContain("WHERE", CurriculumLinking.InPlace(db.Set<ExamQuestion>(), new CurriculumLinking.Place(null, null, null, false)).ToQueryString(), StringComparison.Ordinal);
        }

        /// <summary>Just the question's key and place columns, on the SQL Server provider.</summary>
        private sealed class SqlServerModel : DbContext
        {
            protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) =>
                _ = optionsBuilder.UseSqlServer("Server=none;Database=none;TrustServerCertificate=true");

            protected override void OnModelCreating(ModelBuilder modelBuilder)
            {
                var question = modelBuilder.Entity<ExamQuestion>();
                _ = question.HasKey(t => t.Id);
                string[] kept = [nameof(ExamQuestion.Id), nameof(ExamQuestion.CurriculumBoardId), nameof(ExamQuestion.CurriculumQualificationId), nameof(ExamQuestion.CurriculumSyllabusId)];
                foreach (var property in typeof(ExamQuestion).GetProperties().Where(t => !kept.Contains(t.Name)))
                {
                    _ = question.Ignore(property.Name);
                }
            }
        }
    }
}
