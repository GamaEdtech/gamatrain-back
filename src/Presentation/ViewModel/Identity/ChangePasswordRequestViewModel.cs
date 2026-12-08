namespace GamaEdtech.Presentation.ViewModel.Identity
{
    using GamaEdtech.Common.DataAnnotation;

    /// <summary>Changes the signed-in user's password. Give the code emailed by password/code (the website's way), or the
    /// current password (kept until every client sends the code).</summary>
    public sealed class ChangePasswordRequestViewModel
    {
        /// <summary>The 6-digit code emailed by password/code.</summary>
        [Display]
        public string? Code { get; set; }

        [Display]
        public string? CurrentPassword { get; set; }

        [Display]
        [Required]
        public required string NewPassword { get; set; }

        [Display]
        [Required]
        [Compare(nameof(NewPassword))]
        public required string ConfirmNewPassword { get; set; }
    }
}
