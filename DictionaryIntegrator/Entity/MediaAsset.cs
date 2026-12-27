using Newtonsoft.Json.Linq;

namespace DictionaryIntegrator.Entity;

internal sealed record MediaAsset(Uri Url, bool IsAudio, string Label, string? FileBlock = null,
    DateTimeOffset? Expiry = null, string? BlockId = null)
{
    public static IReadOnlyList<MediaAsset> Sounds(JToken? pronunciations)
    {
        var result = new List<MediaAsset>();
        if (pronunciations is not JArray list) return result;
        foreach (var p in list.OfType<JObject>())
        {
            var id = (string?)p.SelectToken("sound.audio");
            if (string.IsNullOrWhiteSpace(id) || id.Contains('/') || id.Contains('\\')) continue;
            string name = id.ToLowerInvariant();
            string folder = name.StartsWith("bix", StringComparison.Ordinal) ? "bix"
                : name.StartsWith("gg", StringComparison.Ordinal) ? "gg"
                : name[0] is >= 'a' and <= 'z' ? name[..1] : "number";
            var uri = new Uri($"https://media.merriam-webster.com/audio/prons/en/us/mp3/{folder}/{Uri.EscapeDataString(id)}.mp3");
            if (result.Any(x => x.Url == uri)) continue;
            result.Add(new(uri, true, (string?)p["ipa"] ?? (string?)p["mw"] ?? $"發音 {result.Count + 1}"));
        }
        return result;
    }

    public static MediaAsset? Artwork(JToken? art)
    {
        var id = (string?)art?["artid"];
        if (string.IsNullOrWhiteSpace(id)) return null;
        var name = Path.GetFileNameWithoutExtension(id);
        if (name.Length == 0 || name.Any(c => !char.IsLetterOrDigit(c) && c != '-' && c != '_')) return null;
        return new(new Uri($"https://www.learnersdictionary.com/art/ld/{name}.gif"), false,
            (string?)art?["capt"] ?? "Merriam-Webster");
    }

    public static MediaAsset? FromBlock(JToken block)
    {
        var type = (string?)block["type"];
        if (type is not ("audio" or "image" or "embed" or "file")) return null;
        var data = block[type];
        var file = data?["file"];
        var raw = (string?)(file?["url"] ?? data?["external"]?["url"] ?? data?["url"]);
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            uri.IsLoopback || uri.UserInfo.Length != 0) return null;
        var ext = Path.GetExtension(uri.AbsolutePath).ToLowerInvariant();
        bool audio = type == "audio" || (type != "image" && ext is ".mp3" or ".wav");
        if (!audio && type != "image" && ext is not (".jpg" or ".jpeg" or ".gif" or ".png" or ".bmp")) return null;
        var caption = data?["caption"] as JArray;
        var label = caption == null ? "" : string.Concat(caption.Select(t => (string?)t["plain_text"]));
        return new(uri, audio, string.IsNullOrWhiteSpace(label) ? uri.Host : label,
            file == null ? null : (string?)block["id"], file?["expiry_time"]?.ToObject<DateTimeOffset>(), (string?)block["id"]);
    }
}
