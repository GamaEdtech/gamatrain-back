namespace GamaEdtech.Common.Core
{
    using System.Text.RegularExpressions;

    /// <summary>What a request's User-Agent says about the caller.</summary>
    public static partial class UserAgents
    {
        /// <summary>
        /// Whether the User-Agent names a crawler, a link preview, a headless browser or a script (or is missing): such a
        /// request is not a person viewing a page, so it adds no view. A filter for honest clients, not a defence against
        /// one that lies about itself.
        /// </summary>
        public static bool IsBot(string? userAgent) => string.IsNullOrWhiteSpace(userAgent) || BotPattern().IsMatch(userAgent);

        [GeneratedRegex(@"bot\b|bot/|crawl|spider|slurp|scrap|fetch|preview|headless|phantom|puppeteer|playwright|selenium|lighthouse|pagespeed|facebookexternalhit|whatsapp|embedly|monitor|uptime|curl|wget|python|java/|okhttp|go-http|axios|node-fetch|postman|insomnia|httpclient|libwww|ahrefs|semrush|mj12|dataforseo|bytespider|gptbot|claudebot|perplexity|ccbot|applebot|bingbot|googlebot|yandex|baidu|duckduck",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
        private static partial Regex BotPattern();
    }
}
