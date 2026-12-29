namespace GamaEdtech.Data.Dto.Checkout
{
    using System;
    using System.Globalization;
    using System.Linq;
    using System.Text.RegularExpressions;

    /// <summary>
    /// Cleans what the browser says about a checkout's origin before it is stored. The caller controls every value, so only known
    /// devices/platforms, a real country code and a path without its query string are kept; anything else becomes null, never an
    /// error (analytics must not stop a purchase). See docs/business/purchase-funnel.md.
    /// </summary>
    public static partial class CheckoutSourceRules
    {
        public const int MaxPathLength = 300;
        public const int MaxTextLength = 100;

        private static readonly string[] Devices = ["Desktop", "Mobile", "Tablet"];
        private static readonly string[] Platforms = ["Website", "Pwa", "AndroidApp"];
        private static readonly string[] AiHosts = ["chatgpt.com", "chat.openai.com", "openai.com", "perplexity.ai", "claude.ai", "gemini.google.com", "copilot.microsoft.com", "deepseek.com", "grok.com", "meta.ai", "mistral.ai"];
        private static readonly string[] SearchNames = ["google", "bing", "yahoo", "duckduckgo", "yandex", "baidu", "ecosia", "brave", "naver", "qwant"];
        private static readonly string[] SocialHosts = ["facebook.com", "instagram.com", "t.co", "twitter.com", "x.com", "linkedin.com", "youtube.com", "t.me", "telegram.org", "web.telegram.org", "whatsapp.com", "reddit.com", "tiktok.com", "pinterest.com", "threads.net", "org.telegram.messenger"];

        public static string? Device(string? value) => Known(Devices, value);

        public static string? Platform(string? value) => Known(Platforms, value);

        /// <summary>An ISO 3166-1 alpha-2 code; the edge's "unknown" (XX) and Tor (T1) are no country.</summary>
        public static string? Country(string? value)
        {
            var code = value?.Trim().ToUpperInvariant();
            return code is { Length: 2 } && code != "XX" && code.All(char.IsAsciiLetterUpper) ? code : null;
        }

        /// <summary>The path only: a query string or fragment can hold a token or an email.</summary>
        public static string? Path(string? value)
        {
            var path = value?.Trim();
            if (string.IsNullOrEmpty(path) || path[0] != '/')
            {
                return null;
            }

            var end = path.AsSpan().IndexOfAny('?', '#');
            return Cut(end < 0 ? path : path[..end], MaxPathLength);
        }

        /// <summary>The paper, exam, tutorial or post a path is about.</summary>
        public static (string? Type, long? Id) Content(string? path)
        {
            var match = ContentPath().Match(path ?? string.Empty);
            if (!match.Success || !long.TryParse(match.Groups[2].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
            {
                return (null, null);
            }

            return (match.Groups[1].Value switch { "paper" => "Paper", "exam" => "Exam", "tutorial" => "Tutorial", _ => "Post" }, id);
        }

        /// <summary>The host of a referrer (a full URL or a bare host), lower-case and without "www."; null for our own pages.</summary>
        public static string? Referrer(string? value)
        {
            var text = value?.Trim();
            if (string.IsNullOrEmpty(text))
            {
                return null;
            }

            if (!Uri.TryCreate(text.Contains("://", StringComparison.Ordinal) ? text : $"https://{text}", UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host))
            {
                return null;
            }

            var host = uri.Host.ToLowerInvariant();
            host = host.StartsWith("www.", StringComparison.Ordinal) ? host[4..] : host;
            return IsHost(host, "gamatrain.com") || host == "com.gamatrain.app" ? null : Cut(host, MaxTextLength);
        }

        public static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : Cut(value.Trim(), MaxTextLength);

        /// <summary>The marketing channel, from a cleaned referrer and the utm tags. A tag wins: it is what a campaign link says about itself.</summary>
        public static string Channel(string? referrer, string? utmSource, string? utmMedium)
        {
            var medium = utmMedium?.Trim().ToLowerInvariant();
            var source = utmSource?.Trim().ToLowerInvariant();
            return referrer switch
            {
                _ when medium == "email" || source == "email" => "Email",
                // Some assistants tag their links (utm_source=chatgpt.com) and send no referrer.
                _ when AiHosts.Any(t => IsHost(referrer, t) || source == t) => "AiAssistant",
                _ when source is not null || medium is not null => "Campaign",
                null => "Direct",
                _ when SocialHosts.Any(t => IsHost(referrer, t)) => "Social",
                _ when SearchNames.Any(t => referrer.Split('.').Contains(t)) => "Search",
                _ => "Referral",
            };
        }

        private static bool IsHost(string? host, string domain) =>
            host is not null && (host == domain || host.EndsWith($".{domain}", StringComparison.Ordinal));

        private static string? Known(string[] values, string? value) =>
            Array.Find(values, t => string.Equals(t, value?.Trim(), StringComparison.OrdinalIgnoreCase));

        private static string Cut(string value, int length) => value.Length > length ? value[..length] : value;

        [GeneratedRegex("^/(paper|exam|tutorial|post)/([0-9]+)(?:/|$)", RegexOptions.CultureInvariant)]
        private static partial Regex ContentPath();
    }
}
