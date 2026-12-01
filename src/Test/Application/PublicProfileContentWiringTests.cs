namespace GamaEdtech.Test.Application
{
    using GamaEdtech.Application.Interface;
    using GamaEdtech.Application.Service;

    using Microsoft.Extensions.DependencyInjection;

    using Xunit;

    /// <summary>
    /// The public profile services in the application's real container. <c>Lazy&lt;T&gt;</c> is resolved eagerly there, so a
    /// dependency cycle (IdentityService needing PostService, which needs IdentityService) only shows up when the container
    /// builds them: unit tests that construct services by hand never see it, and the app fails at startup.
    /// </summary>
    public class PublicProfileContentWiringTests : TestBase
    {
        [Fact]
        public void ContainerResolvesTheProfileServicesWithoutACycle()
        {
            using var scope = Services.Value!.CreateScope();
            var services = scope.ServiceProvider;

            Assert.NotNull(services.GetRequiredService<IIdentityService>());
            Assert.NotNull(services.GetRequiredService<IPostService>());
            _ = Assert.IsType<PublicProfileContentService>(services.GetRequiredService<IPublicProfileContentService>());
            _ = Assert.IsType<PostService>(services.GetRequiredService<IPostProfileContentService>());
            _ = Assert.IsType<NativePastPaperSource>(services.GetRequiredService<IPastPaperProfileContentService>());
            _ = Assert.IsType<NativeExamSource>(services.GetRequiredService<IExamProfileContentService>());
        }
    }
}
