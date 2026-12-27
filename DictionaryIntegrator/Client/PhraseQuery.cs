using System.Text.RegularExpressions;

namespace DictionaryIntegrator.Client;

internal sealed record PhraseQuery(string Pattern, string Head)
{
    private static readonly string[] Possessive = { "my","your","his","her","its","our","their","one's" };
    private static readonly string[] Reflexive = { "myself","yourself","yourselves","himself","herself","itself","ourselves","themselves","oneself" };

    internal static PhraseQuery? Create(string words) => Create(words, false);

    internal static PhraseQuery? ForDictionary(string words) => Create(words, true);

    private static PhraseQuery? Create(string words, bool includeOrdinary)
    {
        var text = Regex.Replace(words.Trim().TrimEnd('.',',','!','?').Replace('’','\'').ToLowerInvariant(), @"\s+", " ");
        if (text.StartsWith("be set in ", StringComparison.Ordinal)) text = text[3..];
        var tokens = text.Split(' ');
        if (tokens.Length < 2 || (!includeOrdinary && (tokens.Length > 9 || !Regex.IsMatch(tokens[0], "^[a-z-]+$")))) return null;
        for (int i=1; i<tokens.Length; i++)
        {
            string[]? variants = i < tokens.Length - 1 && Possessive.Contains(tokens[i]) ? Possessive
                : Reflexive.Contains(tokens[i]) ? Reflexive : null;
            if (variants == null) continue;
            tokens[i] = variants[^1];
            return new(string.Join(" ", tokens), tokens[0]);
        }
        if (!includeOrdinary) return null;
        var head = tokens[0] is "at" or "in" or "on" or "by" or "for" or "of" or "with" or "to"
            ? tokens[^1] : tokens[0];
        return new(text, head);
    }

    internal bool Matches(string text) => ForDictionary(text)?.Pattern == Pattern;

    internal IEnumerable<string> SearchForms(string input)
    {
        yield return input;
        var family = Pattern.Split(' ').Contains("oneself") ? Reflexive : Possessive;
        foreach (var form in family)
            yield return string.Join(" ", Pattern.Split(' ').Select(t => t == family[^1] ? form : t));
        if (family == Possessive) yield return Pattern.Replace("one's", "one’s");
    }
}
