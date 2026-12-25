namespace GamaEdtech.Presentation.ViewModel.Identity
{
    using System.Text.Json.Serialization;

    using GamaEdtech.Common.Converter;
    using GamaEdtech.Domain.Enumeration;
    using GamaEdtech.Presentation.ViewModel.Experience;

    public sealed class ProfileSettingsResponseViewModel
    {
        public string? UserName { get; set; }

        public string? FirstName { get; set; }

        public string? LastName { get; set; }

        public string? Email { get; set; }

        public int? CountryId { get; set; }

        public int? CityId { get; set; }

        public int? StateId { get; set; }

        public long? SchoolId { get; set; }

        public string? ReferralId { get; set; }

        [JsonConverter(typeof(EnumerationConverter<GenderType, byte>))]
        public GenderType? Gender { get; set; }

        public int? Board { get; set; }

        public int? Grade { get; set; }

        /// <summary>Teacher/student signal - 5 = Teacher, 6 = Student. See ApplicationUser.Group's doc comment / docs/business/identity-and-access.md. Not the same concept as the Teacher/Student values on Role.</summary>
        public int? Group { get; set; }

        public long? CoreId { get; set; }

        public string? AvatarUri { get; set; }

        public string? WalletId { get; set; }

        public bool ProfileUpdated { get; set; }

        [JsonConverter(typeof(FlagsEnumerationConverter<Role>))]
        public Role? Roles { get; set; }

        /// <summary>
        /// Whether the user can open the admin panel (an Admin, or someone granted at least one admin page), so the site
        /// can show a link to it. Only for display: every admin endpoint still checks its own permission.
        /// </summary>
        public bool HasAdminAccess { get; set; }

        [JsonConverter(typeof(EnumerationConverter<ProfileVisibility, byte>))]
        public ProfileVisibility ProfileVisibility { get; set; }

        public string? Biography { get; set; }

        public IEnumerable<string?>? Skills { get; set; }

        public string? CurrentStatusSentence { get; set; }

        [JsonConverter(typeof(EnumerationConverter<UserRateLevel, byte>))]
        public UserRateLevel UserRateLevel { get; set; }

        public IEnumerable<ExperienceResponseViewModel>? Experiences { get; set; }

        public string? Handle { get; set; }

        public DateTimeOffset? OrphanDate { get; set; }
    }
}
