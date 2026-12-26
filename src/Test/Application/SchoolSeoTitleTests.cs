namespace GamaEdtech.Test.Application
{
    using GamaEdtech.Application.Service;
    using GamaEdtech.Data.Dto.School;

    using Xunit;

    public class SchoolSeoTitleTests
    {
        [Theory]
        // The name says "school" already, in any of the directory's languages: only the place is added.
        [InlineData("Lincoln High School", "Chicago", "Illinois", "United States", "Lincoln High School, Chicago | GamaTrain")]
        [InlineData("École Victor Hugo", "Paris", null, "France", "École Victor Hugo, Paris | GamaTrain")]
        [InlineData("مَدْرَسَةُ النُّور", "دبي", null, null, "مَدْرَسَةُ النُّور, دبي | GamaTrain")]
        [InlineData("בי\"ס הרצל", "Tel Aviv", null, "Israel", "בי\"ס הרצל, Tel Aviv | GamaTrain")]
        [InlineData("Київська гімназія", "Київ", null, "Ukraine", "Київська гімназія, Київ | GamaTrain")]
        [InlineData("राजकीय विद्यालय", "Delhi", null, "India", "राजकीय विद्यालय, Delhi | GamaTrain")]
        // It doesn't.
        [InlineData("Sunrise", "Nairobi", null, "Kenya", "Sunrise – School in Nairobi | GamaTrain")]
        [InlineData("Lisec Centre", "Zadar", null, "Croatia", "Lisec Centre – School in Zadar | GamaTrain")]
        // The name has the city, so the next larger place is used, however it is written.
        [InlineData("Springfield High School", "Springfield", "Illinois", "United States", "Springfield High School, Illinois | GamaTrain")]
        [InlineData("École de Montréal", "Montreal", "Quebec", "Canada", "École de Montréal, Quebec | GamaTrain")]
        [InlineData("İstanbul Koleji", "Istanbul", "Istanbul", "Turkey", "İstanbul Koleji, Turkey | GamaTrain")]
        [InlineData("北京第一中学", "北京", "", "China", "北京第一中学, China | GamaTrain")]
        [InlineData("서울초등학교", "서울", "", "South Korea", "서울초등학교, South Korea | GamaTrain")]
        // Part of a word is not the city.
        [InlineData("Yorkshire Hall", "York", null, null, "Yorkshire Hall – School in York | GamaTrain")]
        // Too long: the brand goes, never the name or the place.
        [InlineData("International Academy of Science and Arts", "Johannesburg", null, null, "International Academy of Science and Arts, Johannesburg")]
        // No place left to add.
        [InlineData("  Little  Stars ", null, null, null, "Little Stars | GamaTrain School Finder")]
        public void ATitleSaysTheNameAndWhereTheSchoolIs(string name, string? city, string? state, string? country, string expected) =>
            Assert.Equal(expected, SchoolSeoTitle.WithPlace(name, city, state, country));

        [Fact]
        public void ANameCutInTheMiddleOfACharacterStillHasATitle()
        {
            Assert.Equal("Sunrise – School in Nairobi | GamaTrain", SchoolSeoTitle.WithPlace("Sunrise \uD83C", "Nairobi", null, null));
            Assert.Equal("Sunrise 🌞 – School in Nairobi | GamaTrain", SchoolSeoTitle.WithPlace("Sunrise 🌞", "Nairobi", null, null));
        }

        [Fact]
        public void EverySchoolWithANameHasThePlaceInItsTitle()
        {
            Assert.Equal("Sunrise – School in Nairobi | GamaTrain", SchoolSeoTitle.Of(new SchoolDto { Id = 2, Name = "Sunrise", CityTitle = "Nairobi" }));
            Assert.Equal("Sunrise – School in Nairobi | GamaTrain", SchoolSeoTitle.Of(new SchoolDto { Id = 3, Name = "Sunrise", CityTitle = "Nairobi" }));
            Assert.Null(SchoolSeoTitle.Of(new SchoolDto { Id = 2, Name = " " }));
        }
    }
}
