namespace GamaEdtech.Test.Application
{
    using System;

    using GamaEdtech.Application.Service;
    using GamaEdtech.Common.Identity;
    using GamaEdtech.Domain.Entity.Identity;
    using GamaEdtech.Domain.Enumeration;

    using Xunit;

    // Who is on the boards: students only. An account without a role counts as a learner, since most never pick one.
    public class LeaderboardRankedTests
    {
        private static readonly Func<ApplicationUser, bool> Ranked = LeaderboardService.Ranked.Compile();

        [Fact]
        public void AStudentIsRanked() => Assert.True(Ranked(User(nameof(Role.Student))));

        [Fact]
        public void SomeoneWhoNeverPickedARoleIsRanked() => Assert.True(Ranked(User()));

        [Theory]
        [InlineData(nameof(Role.Teacher))]
        [InlineData(nameof(Role.Parent))]
        [InlineData(nameof(Role.Advisor))]
        [InlineData(nameof(Role.Finance))]
        [InlineData(nameof(Role.Admin))]
        public void AnyOtherRoleIsNotRankedEvenNextToStudent(string role)
        {
            Assert.False(Ranked(User(role)));
            Assert.False(Ranked(User(nameof(Role.Student), role)));
        }

        [Fact]
        public void ADisabledExcludedOrStaffAccountIsNotRanked()
        {
            var disabled = User(nameof(Role.Student));
            disabled.Enabled = false;
            var excluded = User(nameof(Role.Student));
            excluded.ExcludedFromLeaderboards = true;
            var delegated = User(nameof(Role.Student));
            delegated.UserClaims = [new() { ClaimType = PermissionConstants.PermissionPolicy }];

            Assert.False(Ranked(disabled));
            Assert.False(Ranked(excluded));
            Assert.False(Ranked(delegated));
        }

        private static ApplicationUser User(params string[] roles) => new()
        {
            Enabled = true,
            UserClaims = [],
            UserRoles = [.. Array.ConvertAll(roles, t => new ApplicationUserRole { Role = new() { Name = t, NormalizedName = t.ToUpperInvariant() } })],
        };
    }
}
