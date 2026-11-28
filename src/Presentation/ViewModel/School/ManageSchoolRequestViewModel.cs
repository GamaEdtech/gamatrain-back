namespace GamaEdtech.Presentation.ViewModel.School
{
    using System.Collections.Generic;
    using System.Text.Json.Serialization;

    using GamaEdtech.Common.Converter;
    using GamaEdtech.Common.DataAnnotation;
    using GamaEdtech.Domain.Enumeration;

    public sealed class ManageSchoolRequestViewModel
    {
        [Display]
        [Required]
        public string? Name { get; set; }

        [Display]
        public string? LocalName { get; set; }

        [Display]
        [Required]
        [JsonConverter(typeof(EnumerationConverter<SchoolType, byte>))]
        public SchoolType? SchoolType { get; set; }

        [Display]
        public int? StateId { get; set; }

        [Display]
        public string? ZipCode { get; set; }

        [Display]
        public string? Address { get; set; }

        [Display]
        public double? Latitude { get; set; }

        [Display]
        public double? Longitude { get; set; }

        [Display]
        public string? WebSite { get; set; }

        [Display]
        public string? LocalAddress { get; set; }

        [Display]
        public int? CityId { get; set; }

        [Display]
        public int? CountryId { get; set; }

        [Display]
        public string? Email { get; set; }

        [Display]
        public string? FaxNumber { get; set; }

        [Display]
        public string? PhoneNumber { get; set; }

        [Display]
        public string? Quarter { get; set; }

        [Display]
        public long? OsmId { get; set; }

        [Display]
        public IEnumerable<long>? Tags { get; set; }

        [Display]
        public IEnumerable<int>? Boards { get; set; }

        /// <summary>The boards by their lookup id (the curriculum board's <c>LegacyId</c>, the code every other list uses).
        /// Given, it wins over <see cref="Boards"/> (the native list's ids) and writes the school's curriculum boards.</summary>
        [Display]
        public IEnumerable<int>? BoardCodes { get; set; }

        [Display]
        public decimal? Tuition { get; set; }

        [Display]
        public string? Description { get; set; }

        [Display]
        public double? SiteMapPriority { get; set; }

        [Display]
        [JsonConverter(typeof(EnumerationConverter<ChangeFrequency, byte>))]
        public ChangeFrequency? SiteMapChangeFrequency { get; set; }
    }
}
