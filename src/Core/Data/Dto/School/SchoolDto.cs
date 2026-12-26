namespace GamaEdtech.Data.Dto.School
{
    using System.Collections.Generic;
    using System.Text.Json.Serialization;

    using GamaEdtech.Data.Dto.Board;
    using GamaEdtech.Data.Dto.Tag;
    using GamaEdtech.Domain.Enumeration;

    using NetTopologySuite.Geometries;

    public sealed class SchoolDto
    {
        public long Id { get; set; }
        public string? Name { get; set; }
        public string? LocalName { get; set; }

        /// <summary>The title of the school's page in search results; set only where one school's details are read.</summary>
        public string? SeoTitle { get; set; }
        public SchoolType? SchoolType { get; set; }
        public string? ZipCode { get; set; }
        public string? Address { get; set; }
        public string? LocalAddress { get; set; }
        [JsonConverter(typeof(PointJsonConverter))]
        public Point? Coordinates { get; set; }
        public int? CityId { get; set; }
        public string? CityTitle { get; set; }
        public int? CountryId { get; set; }
        public string? CountryTitle { get; set; }
        public int? StateId { get; set; }
        public string? StateTitle { get; set; }
        public string? WebSite { get; set; }
        public string? FaxNumber { get; set; }
        public string? PhoneNumber { get; set; }
        public string? Email { get; set; }
        public string? Quarter { get; set; }
        public long? OsmId { get; set; }
        public decimal? Tuition { get; set; }
        public string? DefaultImageUri { get; set; }
        public IEnumerable<TagDto>? Tags { get; set; }
        public IEnumerable<BoardDto>? Boards { get; set; }
        public string? Description { get; set; }
        public long ViewCount { get; set; }
        public int? CountryRank { get; set; }
        public int? StateRank { get; set; }
        public int? CityRank { get; set; }
        public double? Rating { get; set; }
    }
}
