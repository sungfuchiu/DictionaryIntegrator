using System.Text.RegularExpressions;

namespace DictionaryIntegrator.Entity;

internal sealed record NoteBlock(string Id, string Type, string Text)
{
    public bool Heading => Type.StartsWith("heading_", StringComparison.Ordinal);
    public bool Examples => Heading && Regex.IsMatch(Text.Trim(), @"^example\s+sentences?\s*:?$", RegexOptions.IgnoreCase);
    public bool Bullet => Type is "bulleted_list_item" or "numbered_list_item";
    public bool Blank => Type == "paragraph" && string.IsNullOrWhiteSpace(Text);
    public bool Media => Type is "audio" or "image" or "embed" or "file" or "video";
    public string Label => string.IsNullOrWhiteSpace(Text) ? (Blank ? "（空白段落）" : $"〔{Type}〕") : Text;
}

internal sealed class NoteSense
{
    private static readonly Regex Pos = new(
        @"^(proper noun|phrasal verb|auxiliary verb|modal verb|linking verb|transitive verb|intransitive verb|noun|verb|adjective|adverb|idiom|phrase|pronoun|preposition|conjunction|determiner|interjection|exclamation|suffix|prefix|informal expression|expression|abbreviation|article)(?=$|[\s.:(\[])", RegexOptions.IgnoreCase);
    public static string Normalize(string text) => Pos.Match(text.TrimStart()).Value.ToLowerInvariant();
    public static string Key(string text) => Regex.Replace(text.Trim().Trim('-').Trim(), @"\s+", " ");
    public static string[] Lines(string text) => text.Split('\n').Select(x => x.Trim().Trim('-').Trim())
        .Where(x => x.Length != 0).ToArray();

    public bool Duplicate(string[] lines)
    {
        var seen = new HashSet<string>(Examples.Select(b => Key(b.Text)), StringComparer.OrdinalIgnoreCase);
        return lines.Any(line => !seen.Add(Key(line)));
    }

    public NoteBlock[] Blocks { get; }
    public string Id { get; }
    public string Part { get; }
    public string Gloss { get; }
    public NoteBlock[] Examples { get; }
    public string? ImageAfter => Ambiguous ? null : Blocks.TakeWhile(b => !b.Heading)
        .LastOrDefault(b => b.Type == "paragraph" && !b.Blank || b.Type == "image")?.Id;
    public string? SentenceAfter { get; }
    public string LastId => Blocks.LastOrDefault(b => !b.Blank && b.Type != "divider")?.Id ?? Blocks[^1].Id;
    public bool Ambiguous { get; }

    private NoteSense(NoteBlock[] blocks, string word)
    {
        Blocks = blocks;
        var marker = Array.FindIndex(blocks, b => b.Examples);
        Id = marker < 0 ? blocks[0].Id : blocks[marker].Id;
        var header = blocks.TakeWhile(b => !b.Heading).Where(b => b.Type == "paragraph" && !b.Blank).ToList();
        string StripHeadword(string line)
        {
            if (word.Length > 0 && line.StartsWith(word + " ",StringComparison.OrdinalIgnoreCase))
            {
                var rest = line[word.Length..].TrimStart();
                if (Normalize(rest).Length > 0) return rest;
            }
            return line;
        }
        var labels = header.Select(b => Normalize(StripHeadword(b.Text.Trim())))
            .Where(s => s.Length != 0).Distinct().ToArray();
        Part = labels.FirstOrDefault() ?? "";
        var descriptions = new List<string>();
        foreach (var line in header.SelectMany(b => b.Text.Split('\n')))
        {
            var text = StripHeadword(line.Trim());
            if (Normalize(text).Length > 0)
            {
                text = Pos.Replace(text, "", 1).TrimStart('.',':',' ');
                text = Regex.Replace(text, @"^(\([^)]+\)|specialized\b|informal\b|with \S+)\s*", "",
                    RegexOptions.IgnoreCase);
            }
            text = Regex.Replace(text, @"^(?:(?:[ABC][12]\b|\[[^\]]+\]|\([A-Z ]+\)|(?:(?:US|UK)\s*)?/[^/]+/)\s*)+", "").Trim();
            if (text.Length > 0 && !text.StartsWith("http",StringComparison.OrdinalIgnoreCase)) descriptions.Add(text);
        }
        var english = descriptions.FirstOrDefault(t => !Regex.IsMatch(t, @"[\u3400-\u9fff]"));
        var chinese = descriptions.FirstOrDefault(t => Regex.IsMatch(t, @"[\u3400-\u9fff]"));
        Gloss = string.Join("\n", new[]{english, chinese}.OfType<string>());
        if (Gloss.Length == 0) Gloss = header.FirstOrDefault()?.Text ?? "未辨識區段，展開查看";
        Examples = marker < 0 ? Array.Empty<NoteBlock>() :
            blocks.Skip(marker+1).TakeWhile(b => b.Bullet || b.Blank).Where(b => b.Bullet).ToArray();
        bool extra = marker >= 0 && blocks.Skip(marker+1).Any(b => !b.Bullet && !b.Blank && b.Type != "divider");
        Ambiguous = marker < 0 || labels.Length > 1 || extra || header.Count == 0;
        if (!Ambiguous) SentenceAfter = Examples.LastOrDefault()?.Id ?? Id;
    }

    public IEnumerable<NoteBlock> Details()
    {
        for (int i = 0; i < Blocks.Length; i++)
        {
            var b = Blocks[i];
            if (b.Blank || b.Bullet && string.IsNullOrWhiteSpace(b.Text)) continue;
            if (b.Heading && !Blocks.Skip(i+1).TakeWhile(x => !x.Heading)
                .Any(x => !string.IsNullOrWhiteSpace(x.Text) || x.Media)) continue;
            yield return b;
        }
    }

    public static List<NoteSense> Parse(IReadOnlyList<NoteBlock> blocks, string word = "")
    {
        var result = new List<NoteSense>();
        int start = 0;
        for (int i = 0; i < blocks.Count; i++)
        {
            if (!blocks[i].Examples) continue;
            int end = i + 1;
            while (end < blocks.Count && (blocks[end].Blank || blocks[end].Bullet || blocks[end].Type == "divider")) end++;
            // Media before a definition belongs to the following entry, not the previous example.
            if (end < blocks.Count && !blocks.Skip(end).Any(b => b.Examples) &&
                blocks.Skip(end).All(b => b.Blank || b.Media)) end = blocks.Count;
            result.Add(new NoteSense(blocks.Skip(start).Take(end-start).ToArray(),word));
            start = end;
            i = end - 1;
        }
        if (start < blocks.Count) result.Add(new NoteSense(blocks.Skip(start).ToArray(),word));
        return result;
    }

    public static string? MeaningAfter(List<NoteSense> senses, string pos)
    {
        var part = Normalize(pos);
        if (part.Length == 0 || senses.Count == 0 || senses.Any(s => s.Ambiguous)) return null;
        return (senses.LastOrDefault(s => s.Part == part) ?? senses[^1]).LastId;
    }
}
