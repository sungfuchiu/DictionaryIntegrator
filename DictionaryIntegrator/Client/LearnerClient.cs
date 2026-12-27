using DictionaryIntegrator.Entity;
using Newtonsoft.Json.Linq;
using System.Text.RegularExpressions;

namespace DictionaryIntegrator.Client;

internal static class LearnerClient
{
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(8) };

    internal static async Task<(List<MeaningEntity> Items, string Status)> Lookup(string word, string sentence)
    {
        try
        {
            string key = Properties.Settings.Default.ReadLearnerKey();
            if (string.IsNullOrEmpty(key)) return (new(), "");
            var query = PhraseQuery.ForDictionary(word);
            foreach (var term in query == null ? new[] { word } : new[] { word, query.Head })
            {
                string url = "https://www.dictionaryapi.com/api/v3/references/learners/json/" +
                    Uri.EscapeDataString(term) + "?key=" + Uri.EscapeDataString(key);
                using var response = await Client.GetAsync(url);
                string raw = await response.Content.ReadAsStringAsync();
                if ((int)response.StatusCode == 429) return (new(), "MW 查詢額度受限");
                if ((int)response.StatusCode is 401 or 403 ||
                    (!raw.TrimStart().StartsWith("[") && raw.Contains("key", StringComparison.OrdinalIgnoreCase)))
                    return (new(), "請檢查 Learner’s API Key 與授權");
                if (!response.IsSuccessStatusCode) return (new(), $"MW HTTP {(int)response.StatusCode}");
                if (!raw.TrimStart().StartsWith("[")) return (new(), "MW 回應異常，請確認金鑰");
                var items = query == null ? Parse(raw, word, sentence) : ParsePhrase(raw, word, sentence, query);
                if (items.Count > 0)
                    return (items, query == null ? "Merriam-Webster Learner’s Dictionary" : $"MW · {query.Pattern}  (查詢 {term})");
            }
            return (new(), "MW 查無詞義");
        }
        catch (OperationCanceledException) { return (new(), "MW 查詢逾時"); }
        // Never display request URLs or server messages containing the key.
        catch (Exception) { return (new(), "MW 查詢失敗，請檢查連線及金鑰"); }
    }

    private static string Clean(string? text)
    {
        var value = Regex.Replace(text ?? "", @"\{[^{}|]+\|([^|{}]*)(?:\|[^{}]*)?\}", "$1");
        return Regex.Replace(value.Replace("{bc}", ": ").Replace("{ldquo}", "“").Replace("{rdquo}", "”"),
            @"\{[^{}]*\}", "").Trim(' ', ':');
    }

    // A phrase may only be marked inside an example of a longer headword entry.
    internal static List<MeaningEntity> ParsePhrase(string raw, string word, string sentence, PhraseQuery query)
    {
        var results = new List<MeaningEntity>();
        var illustrations = new List<MeaningEntity>();
        foreach (var entry in JArray.Parse(raw).OfType<JObject>())
        {
            var head = Clean((string?)entry.SelectToken("hwi.hw")).Replace("*", "");
            if (query.Matches(head))
            {
                results.AddRange(Parse(new JArray(entry).ToString(), word, sentence));
                continue;
            }
            foreach (var phrase in (entry["dros"] as JArray ?? new JArray()).OfType<JObject>())
            {
                if (!query.Matches(Clean((string?)phrase["drp"]))) continue;
                var standalone = (JObject)phrase.DeepClone();
                standalone["fl"] = "phrase";
                standalone["hwi"] = new JObject { ["prs"] = phrase["prs"]?.DeepClone() };
                results.AddRange(Parse(new JArray(standalone).ToString(), word, sentence));
            }
            if (entry["def"] is not JArray defs) continue;
            foreach (var dt in defs.Descendants().OfType<JObject>().Select(o => o["dt"]).OfType<JArray>())
            {
                var parts = dt.OfType<JArray>().Where(x => x.Count >= 2).ToList();
                var definition = string.Join(" ", parts.Where(p => (string?)p[0] == "text")
                    .Select(p => Clean((string?)p[1]))).Trim();
                foreach (var vis in parts.Where(p => (string?)p[0] == "vis").SelectMany(p => p[1].OfType<JObject>()))
                {
                    var text = (string?)vis["t"] ?? "";
                    var match = Regex.Matches(text, @"\{phrase\}(.*?)\{/phrase\}")
                        .FirstOrDefault(m => query.Matches(Clean(m.Groups[1].Value)));
                    if (match == null) continue;
                    var explanation = Regex.Match(text[(match.Index + match.Length)..], @"^[\s.,!?]*\[=\s*([^\]]+)\]");
                    var gloss = explanation.Success ? Clean(explanation.Groups[1].Value) : definition;
                    if (gloss.Length == 0) continue;
                    var item = new MeaningEntity(word) { PartOfSpeech = "phrase", Meaning = gloss };
                    item.SetExamples(new[] { Clean(text) }, sentence);
                    illustrations.Add(item);
                }
            }
        }
        return (results.Count > 0 ? results : illustrations).DistinctBy(x => x.Meaning).ToList();
    }

    internal static List<MeaningEntity> Parse(string raw, string word, string sentence)
    {
        var result = new List<MeaningEntity>();
        foreach (var entry in JArray.Parse(raw).OfType<JObject>())
        {
            int start = result.Count;
            var art = MediaAsset.Artwork(entry.SelectToken("artl.art"));
            var sounds = MediaAsset.Sounds(entry["hwi"]?["prs"]);

            void Add(string gloss, IEnumerable<string> examples)
            {
                if (gloss.Length == 0) return;
                var item = new MeaningEntity(word) {
                    Artwork = art, Pronunciations = sounds,
                    Meaning = gloss, PartOfSpeech = (string?)entry["fl"] ?? "phrase",
                    Pronunciation = (string?)entry.SelectToken("hwi.prs[0].ipa") ?? ""
                };
                item.SetExamples(examples, sentence);
                result.Add(item);
            }
            void ReadSenses(JToken? defs)
            {
                if (defs is not JArray groups) return;
                foreach (var sense in groups.Descendants().OfType<JObject>())
                {
                    if (sense["dt"] is not JArray dt) continue;
                    var parts = dt.OfType<JArray>().Where(x => x.Count >= 2).ToList();
                    var gloss = string.Join(" ", parts.Where(x => (string?)x[0] == "text")
                        .Select(x => Clean((string?)x[1]))).Trim();
                    var examples = parts.Where(x => (string?)x[0] == "vis")
                        .SelectMany(x => x[1].OfType<JObject>()).Select(v => Clean((string?)v["t"]));
                    Add(gloss, examples);
                }
            }
            ReadSenses(entry["def"]);
            foreach (var phrase in (entry["dros"] as JArray ?? new JArray()).OfType<JObject>())
                if (string.Equals(Clean((string?)phrase["drp"]), word, StringComparison.OrdinalIgnoreCase))
                {
                    // A headword recording is not necessarily the pronunciation of its phrase.
                    art = MediaAsset.Artwork(phrase.SelectToken("artl.art"));
                    sounds = MediaAsset.Sounds(phrase["prs"]);
                    ReadSenses(phrase["def"]);
                }
            if (result.Count == start && entry["shortdef"] is JArray shorts)
                foreach (var def in shorts) Add(Clean((string?)def), Array.Empty<string>());
        }
        return result;
    }
}
