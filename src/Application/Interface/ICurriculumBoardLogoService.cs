namespace GamaEdtech.Application.Interface
{
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAnnotation;

    /// <summary>
    /// A board's logo, uploaded in the admin or by the board bot: made small (at most <see cref="MaxSide"/> pixels a side) and
    /// stored as WebP in the public <c>BoardLogo</c> container; the board's <c>Logo</c> becomes its address. See
    /// docs/business/curriculum.md, "Board logos".
    /// </summary>
    [Injectable]
    public interface ICurriculumBoardLogoService
    {
        /// <summary>Checks the image (JPG, PNG or WebP by its content, at most <see cref="MaxBytes"/>), resizes and stores it, and
        /// sets it as the board's logo. Answers the logo's public address.</summary>
        Task<ResultData<Uri>> UploadAsync(int boardId, byte[] content, long userId);

        /// <summary>The largest file accepted: 2 MB.</summary>
        const long MaxBytes = 2L * 1024 * 1024;

        /// <summary>A stored logo's longest side, in pixels: sharp at three times the 34-pixel avatar the pickers show, and on a
        /// board page.</summary>
        const int MaxSide = 256;
    }
}
