namespace GamaEdtech.Application.Interface
{
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAnnotation;

    /// <summary>
    /// Writes each image's own <c>width</c>/<c>height</c> into a tutorial's HTML, so the browser keeps the image's place
    /// before it loads and the text below does not jump (CLS). Only images in this site's own storage are measured (the
    /// <c>Tutorial</c> and <c>EditorImage</c> containers, and gama-api's old tutorial links); an image that already has a
    /// width or height, or that cannot be read, is left as it is. See docs/business/tutorials.md, "Image sizes".
    /// </summary>
    [Injectable]
    public interface ITutorialImageSizeService
    {
        /// <summary>The HTML with the sizes of its own unsized images added; the same string when there is nothing to add.</summary>
        Task<string> AddSizesAsync(string? html, CancellationToken cancellationToken = default);

        /// <summary>Adds the sizes to every stored tutorial, a batch at a time (a manual job, safe to run again: sized images
        /// are skipped). Returns how many tutorials changed. Not an edit: <c>LastModifyDate</c> stays as it is.</summary>
        Task<ResultData<int>> FillAsync();
    }
}
