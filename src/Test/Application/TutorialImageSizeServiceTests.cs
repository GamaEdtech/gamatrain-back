namespace GamaEdtech.Test.Application
{
    using System.Net;

    using GamaEdtech.Application.Service;
    using GamaEdtech.Common.Caching;
    using GamaEdtech.Common.DataAccess.UnitOfWork;

    using Microsoft.AspNetCore.Http;
    using Microsoft.Extensions.Logging.Abstractions;

    using SkiaSharp;

    using Xunit;

    using CdnFake = GamaEdtech.Test.Application.NativePastPaperSourceTests.CdnFake;
    using Fake = GamaEdtech.Test.ExamImport.McpSignOutTests.Fake;

    /// <summary>
    /// A tutorial's images get their own width/height: only images in this site's storage are fetched (gama-api's old links
    /// through it), an image that has a size or cannot be read is left as it is, and the rest of the HTML is untouched.
    /// </summary>
    public sealed class TutorialImageSizeServiceTests
    {
        [Fact]
        public async Task OwnImagesGetTheirSizeAndNothingElseChanges()
        {
            List<string> requested = [];
            var html = """
                <p>Clocks</p><p style="text-align: center"><img alt="" src="https://cdn.test/tutorial/2022/08/a.png"></p>
                <img src="https://core.gamatrain.com/uploads/tutorials/2022/08/b.jpg" class="x">
                <img src="https://cdn.test/editorimage/a.png"><img width="10" src="https://cdn.test/tutorial/2022/08/a.png">
                <img src="https://elsewhere.test/a.png"><img src="https://cdn.test/tutorial/missing.png"><img alt="no source">
                """;

            var sized = await Create(requested).AddSizesAsync(html);

            Assert.Equal("""
                <p>Clocks</p><p style="text-align: center"><img width="40" height="30" alt="" src="https://cdn.test/tutorial/2022/08/a.png"></p>
                <img width="640" height="480" src="https://core.gamatrain.com/uploads/tutorials/2022/08/b.jpg" class="x">
                <img width="40" height="30" src="https://cdn.test/editorimage/a.png"><img width="10" src="https://cdn.test/tutorial/2022/08/a.png">
                <img src="https://elsewhere.test/a.png"><img src="https://cdn.test/tutorial/missing.png"><img alt="no source">
                """, sized);
            // Each address once; gama-api's old link read from storage; never another site.
            Assert.Equal(["https://cdn.test/tutorial/2022/08/a.png", "https://cdn.test/tutorial/2022/08/b.jpg", "https://cdn.test/editorimage/a.png",
                "https://cdn.test/tutorial/missing.png"], requested);
        }

        [Fact]
        public async Task HtmlWithoutAnImageIsNotFetched()
        {
            List<string> requested = [];
            var service = Create(requested);

            Assert.Equal("<p>No images</p>", await service.AddSizesAsync("<p>No images</p>"));
            Assert.Equal(string.Empty, await service.AddSizesAsync(null));
            Assert.Empty(requested);
        }

        [Fact]
        public void ASizeIsReadOnlyFromAnImage() => Assert.Equal(((int Width, int Height)?)(40, 30), TutorialImageSizeService.SizeOf(Png(40, 30)));

        [Fact]
        public void SomethingThatIsNotAnImageHasNoSize() => Assert.Null(TutorialImageSizeService.SizeOf("<svg></svg>"u8.ToArray()));

        internal static TutorialImageSizeService Create(List<string> requested, IUnitOfWorkProvider? unitOfWorkProvider = null, ICacheProvider? cacheProvider = null) => new(
            new(() => unitOfWorkProvider!),
            new(() => new HttpContextAccessor()),
            new(() => NullLogger<TutorialImageSizeService>.Instance),
            new(CdnFake.Create),
            new(() => Fake.Create<IHttpClientFactory>(new() { ["CreateClient"] = _ => new HttpClient(new Storage(requested)) })),
            new(() => cacheProvider!));

        internal static byte[] Png(int width, int height) => Encode(width, height, SKEncodedImageFormat.Png);

        private static byte[] Encode(int width, int height, SKEncodedImageFormat format)
        {
            using SKBitmap bitmap = new(width, height);
            bitmap.Erase(SKColors.SteelBlue);
            using var data = bitmap.Encode(format, 80);
            return data.ToArray();
        }

        // The storage: a.png is 40x30, b.jpg 640x480 (answered whole, ignoring the range), anything else missing.
        private sealed class Storage(List<string> requested) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var url = request.RequestUri!.ToString();
                requested.Add(url);
                HttpResponseMessage response = url switch
                {
                    _ when url.EndsWith("/a.png", StringComparison.Ordinal) => new(HttpStatusCode.PartialContent) { Content = new ByteArrayContent(Png(40, 30)) },
                    _ when url.EndsWith("/b.jpg", StringComparison.Ordinal) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(Encode(640, 480, SKEncodedImageFormat.Jpeg)) },
                    _ => new(HttpStatusCode.NotFound),
                };
                return Task.FromResult(response);
            }
        }
    }
}
