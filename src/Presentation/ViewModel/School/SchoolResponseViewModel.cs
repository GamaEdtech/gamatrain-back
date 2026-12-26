namespace GamaEdtech.Presentation.ViewModel.School
{
    using System.Text.Json.Serialization;

    using GamaEdtech.Common.Converter;
    using GamaEdtech.Domain.Enumeration;
    using GamaEdtech.Presentation.ViewModel.Board;
    using GamaEdtech.Presentation.ViewModel.Tag;

    public sealed class SchoolResponseViewModel
    {
        public long Id { get; set; }
        public string? Name { get; set; }
        public string? LocalName { get; set; }

        /// <summary>The title of the school's page in search results.</summary>
        public string? SeoTitle { get; set; }

        [JsonConverter(typeof(EnumerationConverter<SchoolType, byte>))]
        public SchoolType? SchoolType { get; set; }

        public int? StateId { get; set; }
        public string? StateTitle { get; set; }
        public string? ZipCode { get; set; }
        public string? Address { get; set; }
        public string? LocalAddress { get; set; }
        public string? WebSite { get; set; }
        public string? Email { get; set; }
        public double? Latitude { get; set; }
        public double? Longitude { get; set; }
        public int? CityId { get; set; }
        public string? CityTitle { get; set; }
        public int? CountryId { get; set; }
        public string? CountryTitle { get; set; }
        public string? FaxNumber { get; set; }
        public string? PhoneNumber { get; set; }
        public string? Quarter { get; set; }
        public string? Slug { get; set; }
        public long? OsmId { get; set; }
        public IEnumerable<TagResponseViewModel>? Tags { get; set; }
        public IEnumerable<BoardsListResponseViewModel>? Boards { get; set; }
        public string? DefaultImageUri { get; set; }
        public decimal? Tuition { get; set; }
        public string? Description { get; set; }
        public long ViewCount { get; set; }
        public int? CountryRank { get; set; }
        public int? StateRank { get; set; }
        public int? CityRank { get; set; }
        public double? Rating { get; set; }
    }
}
