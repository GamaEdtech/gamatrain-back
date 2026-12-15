namespace GamaEdtech.Application.Service
{
    using System.Globalization;
    using System.Linq;
    using System.Net;
    using System.Net.Http.Headers;
    using System.Text.RegularExpressions;

    using GamaEdtech.Application.Interface;
    using GamaEdtech.Common.Caching;
    using GamaEdtech.Common.Core;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Common.HttpProvider;
    using GamaEdtech.Common.Service;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.AspNetCore.Http;
    using Microsoft.EntityFrameworkCore;
    using Microsoft.Extensions.Logging;

    using SkiaSharp;

    using static GamaEdtech.Common.Core.Constants;

    public sealed partial class TutorialImageSizeService(Lazy<IUnitOfWorkProvider> unitOfWorkProvider, Lazy<IHttpContextAccessor> httpContextAccessor,
        Lazy<ILogger<TutorialImageSizeService>> logger, Lazy<IFileService> fileService, Lazy<IHttpClientFactory> httpClientFactory,
        Lazy<ICacheProvider> cacheProvider)
        : ServiceBase<TutorialImageSizeService>(unitOfWorkProvider, httpContextAccessor, logger), ITutorialImageSizeService
    {
        // The start of a file is enough for a codec to read the size in nearly every image; the whole file only when not.
        private const int HeadBytes = 64 * 1024;
        private const int MaxBytes = 20 * 1024 * 1024;
        private const int MaxSide = 20_000;
        private const int MaxImagesPerPage = 200;
        private const int BatchSize = 50;

        public async Task<string> AddSizesAsync(string? html, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrEmpty(html) || !html.Contains("<img", StringComparison.OrdinalIgnoreCase))
            {
                return html ?? string.Empty;
            }

            var bases = OwnImageBases();
            if (bases.Count == 0)
            {
                return html;
            }

            Dictionary<string, (int Width, int Height)?> sizes = new(StringComparer.Ordinal);
            foreach (Match match in ImageTagRegex().Matches(html))
            {
                if (sizes.Count >= MaxImagesPerPage)
                {
                    break;
                }

                var url = FetchableUrl(match.Value, bases);
                if (url is not null && !sizes.ContainsKey(url))
                {
                    sizes[url] = await MeasureAsync(url, cancellationToken);
                }
            }

            return sizes.Values.All(t => t is null)
                ? html
                : ImageTagRegex().Replace(html, match =>
                    FetchableUrl(match.Value, bases) is { } url && sizes.TryGetValue(url, out var size) && size is var (width, height)
                        ? string.Create(CultureInfo.InvariantCulture, $"<img width=\"{width}\" height=\"{height}\"{match.Value[4..]}")
                        : match.Value);
        }

        public async Task<ResultData<int>> FillAsync()
        {
            try
            {
                var changed = 0;
                long afterId = 0;
                while (true)
                {
                    // One unit of work per batch: the rows are loaded, changed and saved through it (CLAUDE.md).
                    var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                    var batch = await uow.GetRepository<Tutorial>()
                        .GetManyQueryable(t => t.Id > afterId && t.Content != null && t.Content.Contains("<img"), tracking: true)
                        .OrderBy(t => t.Id).Take(BatchSize).ToListAsync();
                    if (batch.Count == 0)
                    {
                        break;
                    }

                    List<long> ids = [];
                    foreach (var tutorial in batch)
                    {
                        var content = await AddSizesAsync(tutorial.Content);
                        if (!string.Equals(content, tutorial.Content, StringComparison.Ordinal))
                        {
                            tutorial.Content = content;
                            tutorial.ContentSize = content.Length;
                            ids.Add(tutorial.Id);
                        }
                    }

                    if (ids.Count > 0)
                    {
                        _ = await uow.SaveChangesAsync();
                        foreach (var id in ids)
                        {
                            await cacheProvider.Value.RemoveAsync(SearchService.TutorialCacheKey(id));
                        }

                        changed += ids.Count;
                    }

                    afterId = batch[^1].Id;
                }

                return new(OperationResult.Succeeded) { Data = changed };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message }] };
            }
        }

        /// <summary>Reads the size from a codec: null for anything that is not an image it knows (an SVG, a page, a broken file).</summary>
        internal static (int Width, int Height)? SizeOf(byte[] bytes)
        {
            var info = SKBitmap.DecodeBounds(bytes);
            return info is { Width: > 0 and <= MaxSide, Height: > 0 and <= MaxSide } ? (info.Width, info.Height) : null;
        }

        // The image's own address when it has no width/height and lives in this site's storage; otherwise null.
        private static string? FetchableUrl(string tag, List<string> bases)
        {
            if (SizeAttributeRegex().IsMatch(tag))
            {
                return null;
            }

            var src = SourceRegex().Match(tag);
            if (!src.Success)
            {
                return null;
            }

            var url = WebUtility.HtmlDecode(src.Groups["v"].Value).Trim();
            var tutorialBase = bases[0];
            var legacy = TutorialContent.TutorialImageRegex().Match(url);
            if (legacy.Success && legacy.Index == 0)
            {
                url = tutorialBase + url[legacy.Length..];
            }

            return bases.Exists(b => url.StartsWith(b, StringComparison.Ordinal)) && !url.Contains("..", StringComparison.Ordinal) ? url : null;
        }

        private static async Task<byte[]?> ReadAsync(HttpResponseMessage response, int limit, CancellationToken cancellationToken)
        {
            if (response.Content.Headers.ContentLength > limit && response.StatusCode != HttpStatusCode.PartialContent)
            {
                return null;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using MemoryStream buffer = new();
            var chunk = new byte[16 * 1024];
            int read;
            while ((read = await stream.ReadAsync(chunk, cancellationToken)) > 0)
            {
                if (buffer.Length + read > limit)
                {
                    return null;
                }

                await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken);
            }

            return buffer.ToArray();
        }

        // The public addresses of the containers tutorial images live in, the Tutorial container first (none without it).
        private List<string> OwnImageBases()
        {
            var tutorial = Base(ContainerType.Tutorial);
            if (tutorial is null)
            {
                return [];
            }

            var editor = Base(ContainerType.EditorImage);
            return editor is null ? [tutorial] : [tutorial, editor];

            string? Base(ContainerType container)
            {
                var probe = fileService.Value.GetStaticFileUrl(new() { FileId = "x", ContainerType = container });
                return string.IsNullOrEmpty(probe) ? null : probe[..^1];
            }
        }

        private async Task<(int Width, int Height)?> MeasureAsync(string url, CancellationToken cancellationToken)
        {
            try
            {
                using var client = httpClientFactory.Value.CreateClient(PublicNetworkHttpClient.Name);
                using HttpRequestMessage head = new(HttpMethod.Get, url);
                head.Headers.Range = new RangeHeaderValue(0, HeadBytes - 1);
                using var response = await client.SendAsync(head, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                if (!response.IsSuccessStatusCode)
                {
                    return null;
                }

                var partial = response.StatusCode == HttpStatusCode.PartialContent;
                var bytes = await ReadAsync(response, partial ? HeadBytes : MaxBytes, cancellationToken);
                var size = bytes is null ? null : SizeOf(bytes);
                if (size is not null || !partial)
                {
                    return size;
                }

                // The size is further in than the start (e.g. a JPEG with a large header): the whole file.
                using var whole = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                if (!whole.IsSuccessStatusCode)
                {
                    return null;
                }

                bytes = await ReadAsync(whole, MaxBytes, cancellationToken);
                return bytes is null ? null : SizeOf(bytes);
            }
            catch (Exception exc) when (exc is HttpRequestException or TaskCanceledException or IOException)
            {
                Logger.Value.LogWarning(exc, "Could not measure a tutorial image");
                return null;
            }
        }

        [GeneratedRegex(@"<img\b[^>]*>", RegexOptions.IgnoreCase)]
        private static partial Regex ImageTagRegex();

        [GeneratedRegex(@"\s(?:width|height)\s*=", RegexOptions.IgnoreCase)]
        private static partial Regex SizeAttributeRegex();

        [GeneratedRegex(@"\ssrc\s*=\s*(?:""(?<v>[^""]*)""|'(?<v>[^']*)'|(?<v>[^\s>]+))", RegexOptions.IgnoreCase)]
        private static partial Regex SourceRegex();
    }
}
