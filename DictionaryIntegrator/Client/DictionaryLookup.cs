using DictionaryIntegrator.Entity;

namespace DictionaryIntegrator.Client;

internal static class DictionaryLookup
{
    private static readonly HttpClient quickClient = new() { Timeout = TimeSpan.FromSeconds(7) };

    internal static async Task<(List<MeaningEntity> Items, string Title, string Message)> Lookup(
        string word, string sentence)
    {
        var (items, status) = await LearnerClient.Lookup(word, sentence);

        var title = (items.Count > 0 ? status : (status.Length > 0 ? status + " → " : "") + "Free Dictionary API")
            + "  |  F2  Cambridge 繁中網頁";
        string message = "查無結果，按 F2 開啟 Cambridge 繁中網頁";
        if (items.Count == 0) try
        {
            var uri = "https://api.dictionaryapi.dev/api/v2/entries/en/" + Uri.EscapeDataString(word.ToLowerInvariant());
            using var response = await quickClient.GetAsync(uri);
            if(response.StatusCode != System.Net.HttpStatusCode.NotFound)
            {
                response.EnsureSuccessStatusCode();
                var entries = Newtonsoft.Json.Linq.JArray.Parse(await response.Content.ReadAsStringAsync());
                var phrase = PhraseQuery.ForDictionary(word);
                foreach(var entry in entries.Where(e => phrase == null || phrase.Matches((string?)e["word"] ?? "")))
                foreach(var sense in entry["meanings"] ?? new Newtonsoft.Json.Linq.JArray())
                foreach(var def in sense["definitions"] ?? new Newtonsoft.Json.Linq.JArray())
                {
                    var gloss = (string?)def["definition"];
                    if(string.IsNullOrWhiteSpace(gloss)) continue;
                    var item = new MeaningEntity(word) {
                        Meaning = gloss, PartOfSpeech = (string?)sense["partOfSpeech"] ?? "phrase",
                        Pronunciation = (string?)entry["phonetic"] ?? ""
                    };
                    item.SetExamples(new[] { (string?)def["example"] ?? "" }, sentence);
                    items.Add(item);
                }
            }
        }
        catch(Exception ex) { message = "F2 開啟繁中網頁。查詢失敗 " + ex.Message; }
        return (items, title, message);
    }
}
