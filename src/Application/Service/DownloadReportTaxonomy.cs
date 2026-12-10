namespace GamaEdtech.Application.Service
{
    using System.Globalization;

    internal static class DownloadReportTaxonomy
    {
        public static string ExtraFileTypeKey(int id) => $"extra:{id.ToString(CultureInfo.InvariantCulture)}";

        public static string TaxonomyTitle(string? title, string fallback, int id) =>
            !string.IsNullOrWhiteSpace(title) ? title.Trim() : $"{fallback} #{id.ToString(CultureInfo.InvariantCulture)}";

        public static string Truncate(string value, int maxLength) => value.Length <= maxLength ? value : value[..maxLength];
    }
}
