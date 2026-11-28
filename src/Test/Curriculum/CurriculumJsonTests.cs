namespace GamaEdtech.Test.Curriculum
{
    using System.Text.Json;

    using GamaEdtech.Data.Dto.Curriculum;
    using GamaEdtech.Domain.Enumeration;

    using Xunit;

    // The admin sends and reads the curriculum's choices by name ("Chips", "OwnAndMaster"), as the other enumerations do.
    public sealed class CurriculumJsonTests
    {
        private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

        [Fact]
        public void AFiltersStyleIsReadAndWrittenByName()
        {
            var filter = JsonSerializer.Deserialize<CurriculumBoardFilterDto>("""{"key":"variant.variant","label":"Variant","style":"Chips","listOrder":5,"isEnabled":true}""", Web)!;
            Assert.Equal(CurriculumFilterStyle.Chips, filter.Style);
            Assert.Contains("\"style\":\"Chips\"", JsonSerializer.Serialize(filter, Web), StringComparison.Ordinal);
        }

        [Fact]
        public void ATabsScopeIsReadByName()
        {
            var tab = JsonSerializer.Deserialize<CurriculumBoardTabDto>("""{"tab":"Exams","scope":"OwnAndMaster"}""", Web)!;
            Assert.Equal((CurriculumContentTab.Exams, CurriculumLinkScope.OwnAndMaster), (tab.Tab, tab.Scope));
        }
    }
}
