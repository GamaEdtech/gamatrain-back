namespace GamaEdtech.Test.Application
{
    using GamaEdtech.Application.Service;
    using GamaEdtech.Domain.Entity;

    using Xunit;

    // An edit drops a post's podcast only when it changes the text the podcast reads (2026-12-05).
    public class PostPodcastRulesTests
    {
        private static Post Saved() => new() { Title = "Cell division", Summary = "Mitosis and meiosis.", Body = "<p>Cells divide.</p>" };

        [Fact]
        public void TheSameTextIsNoChange() =>
            Assert.False(PostService.PodcastTextChanged(Saved(), new() { UserId = 1, Title = "Cell division", Summary = "Mitosis and meiosis.", Body = "<p>Cells divide.</p>" }));

        [Fact]
        public void FieldsTheEditDoesNotSendAreNoChange() => Assert.False(PostService.PodcastTextChanged(Saved(), new() { UserId = 1 }));

        [Theory]
        [InlineData("Cell division II", null, null)]
        [InlineData(null, "Only mitosis.", null)]
        [InlineData(null, null, "<p>Cells divide in two.</p>")]
        public void ANewTitleSummaryOrBodyIsAChange(string? title, string? summary, string? body) =>
            Assert.True(PostService.PodcastTextChanged(Saved(), new() { UserId = 1, Title = title, Summary = summary, Body = body }));

        [Fact]
        public void APostSavedBeforeSanitizingIsComparedCleaned()
        {
            var legacy = Saved();
            legacy.Body = "<p>Cells divide.</p><script>alert(1)</script>";

            // The edit form sends the body back, cleaned on the way in: that alone is not a change of text.
            Assert.False(PostService.PodcastTextChanged(legacy, new() { UserId = 1, Body = "<p>Cells divide.</p>" }));
        }
    }
}
