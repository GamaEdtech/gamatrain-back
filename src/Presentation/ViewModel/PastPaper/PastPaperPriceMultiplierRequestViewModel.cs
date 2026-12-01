namespace GamaEdtech.Presentation.ViewModel.PastPaper
{
    using GamaEdtech.Common.DataAnnotation;

    /// <summary>A past paper's own price multiplier: 0 or more (1 is the normal price, 0 makes its question paper, Word file
    /// and mark scheme free; its extra files keep their document type's price).</summary>
    public sealed class PastPaperPriceMultiplierRequestViewModel
    {
        [Display]
        [Required]
        [System.ComponentModel.DataAnnotations.Range(0, 99999.9999)]
        public decimal? Multiplier { get; set; }
    }
}
