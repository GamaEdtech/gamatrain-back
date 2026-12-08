namespace GamaEdtech.Test.Application
{
    using System;
    using System.Globalization;
    using System.Linq;
    using System.Security.Claims;
    using System.Threading.Tasks;

    using GamaEdtech.Application.Interface;
    using GamaEdtech.Application.Service;
    using GamaEdtech.Common.Caching;
    using GamaEdtech.Data.Dto.Identity;
    using GamaEdtech.Domain.Entity.Identity;

    using Microsoft.AspNetCore.Http;
    using Microsoft.AspNetCore.Identity;
    using Microsoft.Extensions.DependencyInjection;

    using Xunit;

    using static GamaEdtech.Common.Core.Constants;

    /// <summary>
    /// A signed-in user changes their password with a code emailed to the account's address (password/code), not the old
    /// password (since 2026-12-08). See docs/business/identity-and-access.md, "Changing the password with an emailed code".
    /// </summary>
    public class ChangePasswordWithCodeTests : TestBase
    {
        private const string OldPassword = "OldPassword123!";
        private const string NewPassword = "NewPassword456!";

        private static IIdentityService Identity => Services.Value!.GetRequiredService<Lazy<IIdentityService>>().Value;

        private static ICacheProvider Cache => Services.Value!.GetRequiredService<ICacheProvider>();

        private static UserManager<ApplicationUser> Users => Services.Value!.GetRequiredService<UserManager<ApplicationUser>>();

        [Fact]
        public async Task TheEmailedCodeChangesThePassword()
        {
            var user = SignIn(await NewUserAsync("change-code@example.com"));
            var code = await EmailCode.IssueAsync(Cache, EmailCode.Purpose.ChangePassword, user.Email!);

            var result = await Identity.ChangePasswordAsync(new ChangePasswordRequestDto { Code = code, NewPassword = NewPassword });

            Assert.Equal(OperationResult.Succeeded, result.OperationResult);
            Assert.True(await Users.CheckPasswordAsync((await Users.FindByIdAsync(Id(user)))!, NewPassword));

            // Used up: the same code can't change it again.
            var again = await Identity.ChangePasswordAsync(new ChangePasswordRequestDto { Code = code, NewPassword = OldPassword });
            Assert.Equal(OperationResult.NotValid, again.OperationResult);
        }

        [Fact]
        public async Task AWrongCodeOrAnotherPurposesCodeKeepsThePassword()
        {
            var user = SignIn(await NewUserAsync("change-wrong@example.com"));
            var issued = await EmailCode.IssueAsync(Cache, EmailCode.Purpose.ChangePassword, user.Email!);
            var loginCode = await EmailCode.IssueAsync(Cache, EmailCode.Purpose.Login, user.Email!);

            var wrong = await Identity.ChangePasswordAsync(new ChangePasswordRequestDto
            {
                Code = issued == "000000" ? "111111" : "000000",
                NewPassword = NewPassword,
            });
            var otherPurpose = loginCode == issued
                ? wrong
                : await Identity.ChangePasswordAsync(new ChangePasswordRequestDto { Code = loginCode, NewPassword = NewPassword });

            Assert.Equal(OperationResult.NotValid, wrong.OperationResult);
            Assert.Equal(OperationResult.NotValid, otherPurpose.OperationResult);
            Assert.True(await Users.CheckPasswordAsync((await Users.FindByIdAsync(Id(user)))!, OldPassword));
        }

        [Fact]
        public async Task ARefusedPasswordDoesNotCostTheCode()
        {
            var user = SignIn(await NewUserAsync("change-short@example.com"));
            var code = await EmailCode.IssueAsync(Cache, EmailCode.Purpose.ChangePassword, user.Email!);

            var tooShort = await Identity.ChangePasswordAsync(new ChangePasswordRequestDto { Code = code, NewPassword = "a" });
            var fixedUp = await Identity.ChangePasswordAsync(new ChangePasswordRequestDto { Code = code, NewPassword = NewPassword });

            Assert.Equal(OperationResult.NotValid, tooShort.OperationResult);
            Assert.Equal(OperationResult.Succeeded, fixedUp.OperationResult);
        }

        [Fact]
        public async Task AnAccountWithNoPasswordGetsOne()
        {
            var user = SignIn(await NewUserAsync("change-google@example.com"));
            _ = await Users.RemovePasswordAsync((await Users.FindByIdAsync(Id(user)))!);
            var code = await EmailCode.IssueAsync(Cache, EmailCode.Purpose.ChangePassword, user.Email!);

            var result = await Identity.ChangePasswordAsync(new ChangePasswordRequestDto { Code = code, NewPassword = NewPassword });

            Assert.Equal(OperationResult.Succeeded, result.OperationResult);
            Assert.True(await Users.CheckPasswordAsync((await Users.FindByIdAsync(Id(user)))!, NewPassword));
        }

        [Fact]
        public async Task NeitherCodeNorCurrentPasswordIsRefused()
        {
            _ = SignIn(await NewUserAsync("change-nothing@example.com"));

            var result = await Identity.ChangePasswordAsync(new ChangePasswordRequestDto { NewPassword = NewPassword });

            Assert.Equal(OperationResult.NotValid, result.OperationResult);
        }

        [Fact]
        public async Task TheCurrentPasswordStillWorks()
        {
            var user = SignIn(await NewUserAsync("change-old-way@example.com"));

            var result = await Identity.ChangePasswordAsync(new ChangePasswordRequestDto { CurrentPassword = OldPassword, NewPassword = NewPassword });

            Assert.Equal(OperationResult.Succeeded, result.OperationResult);
            Assert.True(await Users.CheckPasswordAsync((await Users.FindByIdAsync(Id(user)))!, NewPassword));
        }

        private static string Id(ApplicationUser user) => user.Id.ToString(CultureInfo.InvariantCulture);

        // A new account, with OldPassword.
        private static async Task<ApplicationUser> NewUserAsync(string email)
        {
            var registered = await Identity.RegisterAsync(new RegistrationRequestDto
            {
                Username = email,
                Email = email,
                Password = OldPassword,
                Code = (await EmailCode.IssueAsync(Cache, EmailCode.Purpose.Register, email))!,
            });
            Assert.True(registered.OperationResult == OperationResult.Succeeded, string.Join("; ", registered.Errors?.Select(e => e.Message) ?? []));

            return (await Users.FindByEmailAsync(email))!;
        }

        // Not async on purpose: the HttpContext is an AsyncLocal, and one set inside an awaited method doesn't reach its caller.
        private static ApplicationUser SignIn(ApplicationUser user)
        {
            Services.Value!.GetRequiredService<IHttpContextAccessor>().HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, Id(user))], "Test")),
            };
            return user;
        }
    }
}
