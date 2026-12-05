namespace GamaEdtech.Application.Service
{
    using GamaEdtech.Application.Interface;
    using GamaEdtech.Common.Core;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Common.Service;
    using GamaEdtech.Domain.Entity.Curriculum;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.AspNetCore.Http;
    using Microsoft.Extensions.Logging;

    using SkiaSharp;

    using static GamaEdtech.Common.Core.Constants;

    public sealed class CurriculumBoardLogoService(Lazy<IUnitOfWorkProvider> unitOfWorkProvider, Lazy<IHttpContextAccessor> httpContextAccessor,
        Lazy<ILogger<CurriculumBoardLogoService>> logger, Lazy<IFileService> fileService)
        : ServiceBase<CurriculumBoardLogoService>(unitOfWorkProvider, httpContextAccessor, logger), ICurriculumBoardLogoService
    {
        // Lossy WebP at this quality keeps a logo's edges and text clean; the lossless encoding is kept instead when it is
        // smaller (flat colours usually are).
        private const int LossyQuality = 90;

        public async Task<ResultData<Uri>> UploadAsync(int boardId, byte[] content, long userId)
        {
            try
            {
                if (content is null || content.LongLength is 0 or > ICurriculumBoardLogoService.MaxBytes)
                {
                    return Refuse("The logo must be at most 2 MB.");
                }

                // The kind comes from the bytes, never from the name: a renamed file (an SVG with a script) is refused.
                if (EditorImageService.Kind(content) is null or "gif")
                {
                    return Refuse("Only a JPG, PNG or WebP logo can be uploaded.");
                }

                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var repository = uow.GetRepository<CurriculumBoard, int>();
                var board = await repository.GetAsync(boardId);
                if (board is null)
                {
                    return new(OperationResult.NotFound) { Errors = [new() { Message = "The board was not found." }] };
                }

                var logo = Optimized(content);
                if (logo is null)
                {
                    return Refuse("The logo could not be read.");
                }

                using MemoryStream stream = new(logo);
                FormFile file = new(stream, 0, logo.LongLength, "file", "logo.webp") { Headers = new HeaderDictionary(), ContentType = "image/webp" };
                var stored = await fileService.Value.CreateFileAsync(new() { File = file, ContainerType = ContainerType.BoardLogo });
                if (stored.OperationResult is not OperationResult.Succeeded || string.IsNullOrEmpty(stored.Data))
                {
                    return new(OperationResult.Failed) { Errors = stored.Errors ?? [new() { Message = "The logo could not be stored." }] };
                }

                var url = fileService.Value.GetStaticFileUrl(new() { FileId = stored.Data, ContainerType = ContainerType.BoardLogo });
                if (!Uri.TryCreate(url, UriKind.Absolute, out var address))
                {
                    return new(OperationResult.Failed) { Errors = [new() { Message = "The logo has no public address." }] };
                }

                // The save hook doesn't stamp the modify date of this entity (see CLAUDE.md), so it is set here.
                (board.Logo, board.LastModifyDate, board.LastModifyUserId) = (address.ToString(), DateTimeOffset.UtcNow, userId);
                _ = await uow.SaveChangesAsync();
                return new(OperationResult.Succeeded) { Data = address };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message }] };
            }
        }

        /// <summary>The logo at most <see cref="ICurriculumBoardLogoService.MaxSide"/> pixels a side (never enlarged), as the
        /// smaller of lossless and lossy WebP; metadata is dropped by the re-encoding. Null when it can't be decoded. Internal for
        /// the tests.</summary>
        internal static byte[]? Optimized(byte[] content)
        {
            using var decoded = SKBitmap.Decode(content);
            if (decoded is null)
            {
                return null;
            }

            var scale = Math.Min(1d, (double)ICurriculumBoardLogoService.MaxSide / Math.Max(decoded.Width, decoded.Height));
            var (width, height) = (Math.Max(1, (int)Math.Round(decoded.Width * scale)), Math.Max(1, (int)Math.Round(decoded.Height * scale)));
            using var resized = scale < 1
                ? decoded.Resize(new SKImageInfo(width, height, decoded.ColorType, decoded.AlphaType), new SKSamplingOptions(SKCubicResampler.Mitchell))
                : null;
            using var pixmap = (resized ?? decoded).PeekPixels();
            if (pixmap is null)
            {
                return null;
            }

            using var lossless = pixmap.Encode(new SKWebpEncoderOptions(SKWebpEncoderCompression.Lossless, 100));
            using var lossy = pixmap.Encode(new SKWebpEncoderOptions(SKWebpEncoderCompression.Lossy, LossyQuality));
            return (lossless, lossy) switch
            {
                (null, null) => null,
                (null, _) => lossy.ToArray(),
                (_, null) => lossless.ToArray(),
                _ => lossless.Size <= lossy.Size ? lossless.ToArray() : lossy.ToArray(),
            };
        }

        private static ResultData<Uri> Refuse(string message) => new(OperationResult.NotValid) { Errors = [new() { Message = message }] };
    }
}
