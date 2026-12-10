namespace GamaEdtech.Application.Service
{
    using System.Net;

    /// <summary>
    /// The site's logo at the top of the emails (practice reminder, weekly report): the website's own header logo
    /// (<c>gamatrain-logo-black.svg</c>) as a PNG, since email clients don't show SVG (<c>/images/gamatrain-logo-email.png</c>,
    /// 3x for sharp screens, shown at 129x32). Until 2026-12-09 the emails showed an older version of the logo
    /// (<c>gamatrain-logo-black.png</c>).
    /// </summary>
    internal static class EmailLogo
    {
        /// <summary>The logo, linking to the site, with "GamaTrain" as its text for clients that block images.</summary>
        internal static string Html(string site) =>
            $"<a href=\"{WebUtility.HtmlEncode(site)}\" style=\"text-decoration:none\"><img src=\"{WebUtility.HtmlEncode($"{site}/images/gamatrain-logo-email.png")}\" width=\"129\" height=\"32\" alt=\"GamaTrain\" style=\"display:block;border:0\"></a>";
    }
}
