namespace GamaEdtech.Test.Security
{
    using GamaEdtech.Common.Security;

    using Xunit;

    public class JunkTextTests
    {
        [Theory]
        [InlineData("Hgfdghc")]
        [InlineData("asdasd")]
        [InlineData("jkjkjk")]
        [InlineData("sdfghjk xcvbn")]
        [InlineData("aaaaaa")]
        [InlineData("....")]
        [InlineData("   ")]
        [InlineData(null)]
        public void AKeyboardMashIsJunk(string? text) => Assert.True(JunkText.IsJunk(text));

        [Theory]
        [InlineData("Good")]
        [InlineData("ok")]
        [InlineData("It was pressuring")]
        [InlineData("Too hard, fix Q3")]
        [InlineData("Très bien")]
        [InlineData("rhythm")]
        [InlineData("Hgfdghc but good")]
        [InlineData("خیلی خوب بود")]
        [InlineData("በጣም ጥሩ")]
        public void ARealCommentIsNot(string text) => Assert.False(JunkText.IsJunk(text));
    }
}
