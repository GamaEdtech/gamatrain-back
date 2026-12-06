namespace GamaEdtech.Common.Security
{
    using System.Globalization;
    using System.Text;

    /// <summary>
    /// Tells a keyboard mash ("Hgfdghc", "asdasd", "....") from a real short comment ("Good", "ok", "Too hard"), so a
    /// rating can be kept while a throwaway comment is dropped (and earns no points). Deliberately lenient: a comment is
    /// junk only when not one of its words looks like a word, and only Latin letters are judged; any other script
    /// (Amharic, Arabic, Persian, ...) is taken as real.
    /// </summary>
    public static class JunkText
    {
        private const string Vowels = "aeiouy";

        public static bool IsJunk(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return true;
            }

            StringBuilder word = new();
            foreach (var c in text)
            {
                if (char.IsLetter(c))
                {
                    _ = word.Append(c);
                    continue;
                }

                if (LooksReal(word.ToString()))
                {
                    return false;
                }

                _ = word.Clear();
            }

            return !LooksReal(word.ToString());
        }

        /// <summary>A word looks real unless it is Latin letters with no vowel, a run of 5 consonants, one letter 3 times in a
        /// row, or a short chunk repeated ("asdasd", "jkjkjk").</summary>
        private static bool LooksReal(string word)
        {
            if (word.Length == 0)
            {
                return false;
            }

            var letters = Fold(word);
            if (letters.Any(c => c is < 'a' or > 'z'))
            {
                return true;
            }

            if (!letters.Any(c => Vowels.Contains(c, StringComparison.Ordinal)))
            {
                return false;
            }

            var consonants = 0;
            var same = 1;
            for (var i = 0; i < letters.Length; i++)
            {
                consonants = Vowels.Contains(letters[i], StringComparison.Ordinal) ? 0 : consonants + 1;
                same = i > 0 && letters[i] == letters[i - 1] ? same + 1 : 1;
                if (consonants >= 5 || same >= 3)
                {
                    return false;
                }
            }

            return !IsRepeatedChunk(letters);
        }

        private static bool IsRepeatedChunk(string letters)
        {
            if (letters.Length < 6)
            {
                return false;
            }

            for (var size = 1; size <= 3; size++)
            {
                if (letters.Length % size == 0 && letters.Replace(letters[..size], string.Empty, StringComparison.Ordinal).Length == 0)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Lower case without accents ("Très" → "tres"), so accented Latin words are judged like plain ones.</summary>
        private static string Fold(string word)
        {
            StringBuilder folded = new(word.Length);
            foreach (var c in word.Normalize(NormalizationForm.FormD))
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                {
                    _ = folded.Append(char.ToLowerInvariant(c));
                }
            }

            return folded.ToString();
        }
    }
}
