namespace GamaEdtech.Test.Infrastructure
{
    using GamaEdtech.Domain.Entity.Identity;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.AspNetCore.Http;
    using Microsoft.Extensions.Configuration;
    using Microsoft.Extensions.DependencyInjection;

    using Xunit;

    using TestApplicationDBContext = GamaEdtech.Test.Application.ExamAnalysisServiceTests.TestApplicationDBContext;

    // A new user that left ProfileVisibility unset was written as NULL into a NOT NULL column (EF sends the converted value,
    // so the column's database default never applies). Every new Google sign-in failed that way from 2026-11-18. The user is
    // built here the way GoogleAuthenticationProvider and IdentityService.CreateUserAsync build it: without the property.
    public sealed class ApplicationUserDefaultsTests : IDisposable
    {
        private readonly ServiceProvider serviceProvider;
        private readonly TestApplicationDBContext context;

        public ApplicationUserDefaultsTests()
        {
            Environment.SetEnvironmentVariable("Test", "True");
            ServiceCollection services = new();
            _ = services.AddLogging();
            _ = services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["EnableAudit"] = bool.FalseString }).Build());
            _ = services.AddSingleton<IHttpContextAccessor, HttpContextAccessor>();
            _ = services.AddSingleton<TestApplicationDBContext>();
            serviceProvider = services.BuildServiceProvider();
            context = serviceProvider.GetRequiredService<TestApplicationDBContext>();
        }

        public void Dispose()
        {
            context.Dispose();
            serviceProvider.Dispose();
        }

        [Fact]
        public void ANewUserIsPrivateByDefault()
        {
            var user = new ApplicationUser { UserName = "new@example.com", Email = "new@example.com", Enabled = true };

            Assert.Equal(ProfileVisibility.Private, user.ProfileVisibility);
        }

        [Fact]
        public void EveryRequiredSmartEnumOfANewUserHasAValue()
        {
            var user = new ApplicationUser { UserName = "new@example.com", Email = "new@example.com", Enabled = true };
            var entry = context.Entry(user);

            var missing = context.Model.FindEntityType(typeof(ApplicationUser))!.GetProperties()
                .Where(t => !t.IsNullable && !t.IsShadowProperty() && t.GetValueConverter() is not null && t.ClrType.IsClass)
                .Where(t => entry.Property(t.Name).CurrentValue is null)
                .Select(t => t.Name)
                .ToList();

            Assert.Empty(missing);
        }
    }
}
