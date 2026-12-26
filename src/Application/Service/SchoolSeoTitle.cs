namespace GamaEdtech.Application.Service
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics.CodeAnalysis;
    using System.Linq;
    using System.Text;
    using System.Text.RegularExpressions;

    using GamaEdtech.Data.Dto.School;

    /// <summary>
    /// The title of a school's page in search results: the name, then where the school is, because most names don't say it and
    /// many schools share one ("Lincoln High School, Chicago | GamaTrain"). "School in ..." is added only when the name has no
    /// word of its own for a school ("Sunrise – School in Nairobi | GamaTrain"). See docs/business/schools-directory.md,
    /// "Page title".
    /// </summary>
    public static partial class SchoolSeoTitle
    {
        private const string Brand = "GamaTrain";

        // Search results cut a longer title on most screens, so the brand gives way first. The name and the place are never cut.
        private const int TitleLength = 60;

        // The start of a word that already says "school", in the languages the directory's names use.
        private static readonly string[] SchoolWordStarts = Normalized(
        [
            // English, Romance and Germanic languages.
            "school", "academy", "academi", "college", "institut", "kindergarten", "preschool", "nursery", "gymnasi", "lyce", "lycé", "universi",
            "escuela", "escola", "colegio", "colégio", "colegiu", "liceo", "liceu", "guarder", "creche", "crèche", "école", "ecole", "collège", "maternelle", "scolaire", "escolar", "secundaria", "educativ", "schol",
            "schul", "hochschul", "grundschul", "scuola", "istituto", "asilo", "basisschool", "skol", "förskol", "skole", "barnehage", "børnehave",
            // Slavic, Baltic, Turkic, South-East Asian and African languages in Latin script.
            "škol", "szkoł", "szkol", "liceum", "technikum", "przedszkol", "gymnáz", "gimnaz", "mateřsk", "matersk", "școal", "şcoal", "grădini",
            "okul", "ilkokul", "ortaokul", "anaokul", "kolej", "akadem", "kreş", "sekolah", "madrasa", "madrassa", "madrasat", "madrese", "maktab", "perguruan", "shule", "skuli", "vidyalaya", "viduhala", "chekechea",
            // Cyrillic and Greek.
            "школ", "гимнази", "гімназі", "лицей", "ліцей", "училищ", "колледж", "коледж", "академи", "вртић", "σχολ", "λύκει", "λυκει", "γυμνάσι", "γυμνασι", "κολέγι", "νηπιαγωγεί", "δημοτικ",
            // Hebrew, Arabic, Persian and Urdu.
            "בית ספר", "בי״ס", "מכללה", "ישיבה", "גן ילדים", "مدرس", "مدارس", "معهد", "أكاديمي", "اكاديمي", "كلية", "روضة", "حضانة", "ثانوية", "اعدادية", "إعدادية", "متوسطة", "ابتدائية", "جامعة", "دانشگاه", "قوتابخان", "آموزشگاه", "دبستان", "دبیرستان", "هنرستان", "کودکستان",
            "اسکول", "کالج", "اکیڈمی",
            // Indian languages.
            "विद्यालय", "स्कूल", "पाठशाला", "महाविद्यालय", "कॉलेज", "विद्या", "বিদ্যালয়", "স্কুল", "পাঠশালা", "মহাবিদ্যালয়", "কলেজ", "মাদ্রাসা",
        ]);

        // Short words that also start other words or names, so only the whole word counts.
        private static readonly string[] SchoolWords = ["kita", "lise", "lisesi", "sdn", "smp", "sma", "smk"];

        // Written without spaces between words, or joined to the word before: found anywhere in the name.
        private static readonly string[] SchoolWordParts = Normalized(
        [
            "学校", "學校", "学院", "學院", "中学", "中學", "小学", "小學", "大学", "大學", "高中", "高校", "学園", "スクール", "幼儿园", "幼兒園", "幼稚園", "幼稚园", "保育園",
            "학교", "학원", "유치원", "어린이집", "โรงเรียน", "วิทยาลัย", "อนุบาล", "สถาบัน",
            "विद्यालय", "বিদ্যালয়", "schule", "school", "skola", "skolan", "skole", "okulu",
        ]);

        /// <summary>
        /// The title test (from 2026-12-26): schools with an even id get the title with the place, the others keep the earlier
        /// one, to compare the two in search results. To end it, answer true.
        /// </summary>
        public static bool HasPlace(long schoolId) => schoolId % 2 == 0;

        /// <summary>The school's title, or null when it has no name.</summary>
        public static string? Of([NotNull] SchoolDto school)
        {
            var name = Clean(school.Name);
            return (name.Length > 0, HasPlace(school.Id)) switch
            {
                (false, _) => null,
                (true, true) => WithPlace(name, school.CityTitle, school.StateTitle, school.CountryTitle),
                _ => Plain(name),
            };
        }

        /// <summary>The title with the smallest place the name doesn't have yet: "Springfield High School" gets its state.</summary>
        public static string WithPlace(string? name, string? city, string? state, string? country)
        {
            var cleanName = Clean(name);
            var place = new[] { city, state, country }.Select(Clean).FirstOrDefault(t => t.Length > 0 && !Mentions(cleanName, t));
            if (place is null)
            {
                return Plain(cleanName);
            }

            var title = SaysSchool(cleanName) ? $"{cleanName}, {place}" : $"{cleanName} – School in {place}";
            var branded = $"{title} | {Brand}";
            return branded.Length <= TitleLength ? branded : title;
        }

        private static string Plain(string name) => $"{name} | {Brand} School Finder";

        private static bool SaysSchool(string name)
        {
            var words = AsWords(name);
            return Array.Exists(SchoolWords, t => words.Contains($" {t} ", StringComparison.Ordinal))
                || Array.Exists(SchoolWordStarts, t => words.Contains($" {t}", StringComparison.Ordinal))
                || Array.Exists(SchoolWordParts, t => words.Contains(t, StringComparison.Ordinal));
        }

        private static bool Mentions(string name, string place) => UnspacedScript().IsMatch(place)
            ? Normalize(name).Contains(Normalize(place), StringComparison.Ordinal)
            : AsWords(name).Contains(AsWords(place), StringComparison.Ordinal);

        // Half a character (a name cut in the middle of an emoji) goes first: Normalize throws on it.
        private static string Clean(string? text) => Spaces().Replace(HalfCharacter().Replace(text ?? string.Empty, string.Empty), " ").Trim();

        // The text as words with one space around each, so " york " is found in "New York" but not in "Yorkshire".
        private static string AsWords(string text) => $" {NotWord().Replace(Normalize(text), " ").Trim()} ";

        private static string[] Normalized(IEnumerable<string> words) => [.. words.Select(Normalize)];

        // Same word, one spelling: accents and Arabic vowel marks go, and a quote inside a Hebrew word is always the same one.
        // Accents go before the lower case: a Turkish capital "İ" is then a plain "I".
        [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Compared with lower case word lists")]
        private static string Normalize(string text) =>
            HebrewQuote().Replace(Marks().Replace(text.Normalize(NormalizationForm.FormKD), string.Empty).ToLowerInvariant(), "״");

        [GeneratedRegex(@"[\uD800-\uDBFF](?![\uDC00-\uDFFF])|(?<![\uD800-\uDBFF])[\uDC00-\uDFFF]")]
        private static partial Regex HalfCharacter();

        [GeneratedRegex(@"\s+")]
        private static partial Regex Spaces();

        [GeneratedRegex(@"[\u0300-\u036F\u064B-\u065F\u0670]")]
        private static partial Regex Marks();

        [GeneratedRegex(@"(?<=\p{IsHebrew})[""'׳״](?=\p{IsHebrew})")]
        private static partial Regex HebrewQuote();

        [GeneratedRegex(@"[^\p{L}\p{M}\p{N}״]+")]
        private static partial Regex NotWord();

        [GeneratedRegex(@"[\p{IsCJKUnifiedIdeographs}\p{IsCJKUnifiedIdeographsExtensionA}\p{IsHiragana}\p{IsKatakana}\p{IsHangulSyllables}\p{IsThai}]")]
        private static partial Regex UnspacedScript();
    }
}
