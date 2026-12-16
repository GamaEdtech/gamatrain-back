namespace GamaEdtech.Presentation.ViewModel.School
{
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAnnotation;

    public sealed class SchoolsRequestViewModel
    {
        [Display]
        public PagingDto? PagingDto { get; set; } = new() { PageFilter = new(), };

        /// <summary>Part of the school's name, or its id.</summary>
        [Display]
        public string? Name { get; set; }

        /// <summary><c>views</c> (most viewed first, the default), <c>name</c> (A-Z) or <c>newest</c>.</summary>
        [Display]
        public string? Sort { get; set; }
    }
}
