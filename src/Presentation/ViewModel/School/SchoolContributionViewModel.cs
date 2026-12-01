namespace GamaEdtech.Presentation.ViewModel.School
{
    using System.Collections.Generic;
    using System.Text.Json.Serialization;

    using GamaEdtech.Common.Converter;
    using GamaEdtech.Domain.Enumeration;
    using GamaEdtech.Presentation.ViewModel.Tag;

    public sealed class SchoolContributionViewModel
    {
        public string? Name { get; set; }

        public string? LocalName { get; set; }

        [JsonConverter(typeof(EnumerationConverter<SchoolType, byte>))]
        public SchoolType? SchoolType { get; set; }

        public int? StateId { get; set; }

        public string? ZipCode { get; set; }

        public string? Address { get; set; }

        public double? Latitude { get; set; }

        public double? Longitude { get; set; }

        public string? WebSite { get; set; }

        public string? LocalAddress { get; set; }

        public int? CityId { get; set; }

        public int? CountryId { get; set; }

        public string? Email { get; set; }

        public string? FaxNumber { get; set; }

        public string? PhoneNumber { get; set; }

        public string? Quarter { get; set; }

        public IEnumerable<TagResponseViewModel>? Tags { get; set; }

        public IEnumerable<int>? Boards { get; set; }

        /// <summary>The boards by their lookup id (the curriculum board's <c>LegacyId</c>, the code every other list uses).
        /// Given, it wins over <see cref="Boards"/> (the native list's ids) and writes the school's curriculum boards.</summary>
        public IEnumerable<int>? BoardCodes { get; set; }

        public decimal? Tuition { get; set; }

        public string? Description { get; set; }
        public IEnumerable<SchoolLocalizedValueViewModel>? LocalizedValues { get; set; }
    }
}
