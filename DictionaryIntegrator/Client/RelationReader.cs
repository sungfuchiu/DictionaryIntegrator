using Newtonsoft.Json.Linq;

namespace DictionaryIntegrator.Notion;

internal partial class NotionClient
{
    internal sealed record LinkGroup(string Label, bool Categories, string[] Ids);
    internal sealed record LinkPage(string Id, string Name, LinkGroup[] Groups, bool MissingRelation, bool HiddenCategory);
    private static readonly (string Field, string Label, bool Categories)[] WordFields =
    {
        ("summary", "所屬分類", true), ("Synonym", "同義詞", false), ("Antonym", "反義詞", false),
        ("Related", "相關詞", false), ("word family", "字族", false), ("Field", "領域", false),
        ("Summary", "詞庫內關聯 · Summary", false)
    };
    private static readonly (string Field, string Label, bool Categories)[] CategoryFields =
    {
        ("parent", "上層分類", true), ("children", "下層分類", true),
        ("😎 Vocabulary", "直接收錄的詞彙", false), ("synonom", "近義分類", true),
        ("antonym", "反義分類", true), ("related", "相關分類", true)
    };

    private readonly Dictionary<string, (string Name, DateTime Expires)> titles = new();
    private readonly SemaphoreSlim reading = new(1, 1);
    private long nextRead;

    private async Task<JObject> RelationGet(string path, CancellationToken token)
    {
        await reading.WaitAsync(token);
        try
        {
            var wait = nextRead - Environment.TickCount64;
            if (wait > 0) await Task.Delay((int)wait, token);
            nextRead = Environment.TickCount64 + 360;
            return await Send(HttpMethod.Get, "https://api.notion.com/v1/" + path, token: token);
        }
        finally { reading.Release(); }
    }

    private static string PageName(JObject props)
    {
        var title = props.Properties().Select(p => p.Value["title"]).OfType<JArray>().FirstOrDefault();
        var text = title == null ? "" : string.Concat(title.Select(t => (string?)t["plain_text"])).Trim();
        return text.Length == 0 ? "未命名" : text;
    }

    internal async Task<string> RelationName(string id, CancellationToken token)
    {
        if (titles.TryGetValue(id, out var cached) && cached.Expires > DateTime.UtcNow) return cached.Name;
        var page = await RelationGet("pages/" + Uri.EscapeDataString(id), token);
        var name = PageName((JObject)page["properties"]!);
        titles[id] = (name, DateTime.UtcNow.AddMinutes(10));
        return name;
    }

    private bool? categoryVisible;

    internal void ClearRelationNames()
    {
        titles.Clear();
        categoryVisible = null;
    }

    // A page may report summary: [] while the database schema hides summary entirely.
    // Check the schema once per session, without discarding visible same-database links.
    private async Task<bool> CategoryHidden(CancellationToken token)
    {
        if (categoryVisible.HasValue) return !categoryVisible.Value;
        try
        {
            var schema = await RelationGet("databases/" + Uri.EscapeDataString(databaseId), token);
            if (schema["properties"] is not JObject props) return false;
            categoryVisible = props.GetValue("summary", StringComparison.Ordinal)?["relation"] != null;
            return !categoryVisible.Value;
        }
        catch (Exception) when (!token.IsCancellationRequested) { return false; }
    }

    internal async Task<LinkPage> ReadLinks(string id, bool category, CancellationToken token = default)
    {
        var path = "pages/" + Uri.EscapeDataString(id);
        var page = await RelationGet(path, token);
        var props = (JObject)page["properties"]!;
        var name = PageName(props);
        titles[id] = (name, DateTime.UtcNow.AddMinutes(10));
        var groups = new List<LinkGroup>();
        var fields = category ? CategoryFields : WordFields;
        foreach (var field in fields)
        {
            // Notion has both Summary (word) and summary (category).
            var prop = props.GetValue(field.Field, StringComparison.Ordinal);
            if (prop?["relation"] is not JArray refs) continue;
            var ids = refs.Select(t => (string?)t["id"]).OfType<string>().ToList();
            if ((bool?)prop["has_more"] == true)
            {
                var property = Uri.EscapeDataString(Uri.UnescapeDataString((string)prop["id"]!));
                string? cursor = null;
                do
                {
                    var url = $"{path}/properties/{property}?page_size=100";
                    if (cursor != null) url += "&start_cursor=" + Uri.EscapeDataString(cursor);
                    var batch = await RelationGet(url, token);
                    foreach (var row in (JArray)batch["results"]!)
                        if ((string?)row["relation"]?["id"] is string target) ids.Add(target);
                    cursor = (bool?)batch["has_more"] == true ? (string?)batch["next_cursor"] : null;
                } while (!string.IsNullOrEmpty(cursor));
            }
            if (ids.Count > 0)
                groups.Add(new(field.Label, field.Categories, ids.Distinct(StringComparer.OrdinalIgnoreCase).ToArray()));
        }
        bool missing = props[category ? "😎 Vocabulary" : "summary"]?["relation"] == null;
        bool hidden = !category && !missing && !groups.Any(g => g.Categories) && await CategoryHidden(token);
        return new(id, name, groups.ToArray(), missing, hidden);
    }
}
