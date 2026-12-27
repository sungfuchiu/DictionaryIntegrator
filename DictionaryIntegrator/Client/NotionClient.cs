using DictionaryIntegrator.Entity;
using DictionaryIntegrator.Properties;
using DictionaryIntegrator.Utility;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Dynamic;
using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace DictionaryIntegrator.Notion
{
    internal partial class NotionClient
    {
        private static readonly HttpClient Shared = new() { Timeout = TimeSpan.FromSeconds(20) };
        private readonly HttpClient client;
        private readonly string key;
        private readonly string databaseId;
        public bool Ready => key.Length > 0 && databaseId.Length > 0;

        public NotionClient()
        {
            client = Shared;
            databaseId = Settings.Default.DatabaseId?.Trim() ?? "";
            try { key = Settings.Default.ReadNotionKey(); }
            catch { key = ""; }
        }

        internal NotionClient(HttpClient client, string key, string databaseId)
        {
            this.client = client;
            this.key = key;
            this.databaseId = databaseId;
        }

        // Only explicit conflicts and rate limits can be replayed. Never replay a timeout.
        private async Task<JObject> Send(HttpMethod method, string url, object? data = null, CancellationToken token = default)
        {
            if (!Ready) throw new InvalidOperationException("請先設定 Notion 金鑰與資料庫。");
            var json = data == null ? null : JsonConvert.SerializeObject(data);
            for (int attempt = 0; ; attempt++)
            {
                using var request = new HttpRequestMessage(method, url);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
                request.Headers.Add("Notion-Version", "2022-06-28");
                if (json != null) request.Content = new StringContent(json, Encoding.UTF8, "application/json");
                using var response = await client.SendAsync(request, token);
                if (attempt < 3 && response.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.TooManyRequests)
                {
                    var retry = response.Headers.RetryAfter;
                    var delay = retry?.Delta ?? (retry?.Date - DateTimeOffset.UtcNow)
                        ?? TimeSpan.FromMilliseconds(400 << attempt);
                    if (delay > TimeSpan.FromSeconds(30)) response.EnsureSuccessStatusCode();
                    await Task.Delay(delay > TimeSpan.Zero ? delay : TimeSpan.FromMilliseconds(400), token);
                    continue;
                }
                response.EnsureSuccessStatusCode();
                if (method == HttpMethod.Patch || url.EndsWith("/pages"))
                {
                    // A confirmed write must not be replayed if the response body is missing.
                    try { return JObject.Parse(await response.Content.ReadAsStringAsync()); }
                    catch (JsonException) { return new JObject(); }
                }
                return JObject.Parse(await response.Content.ReadAsStringAsync());
            }
        }

        internal sealed class UploadFailure : Exception
        {
            public UploadFailure(string detail, Exception inner) : base(detail, inner) { }
        }

        private async Task<List<dynamic>> MediaBlocks(MeaningEntity item)
        {
            var blocks = new List<dynamic>();
            if (!string.IsNullOrEmpty(item.UsAudioUrl))
                blocks.Add(new { type = "audio", audio = new { type = "external", external = new { url = item.UsAudioUrl } } });
            if (item.AttachedPng is byte[] bytes)
            {
                blocks.Add(await UploadImage(bytes));
            }
            else if (!string.IsNullOrEmpty(item.PictureURL))
                blocks.Add(NotionFormatter.AddImage(item.PictureURL));
            return blocks;
        }

        private async Task<object> UploadImage(byte[] bytes)
        {
            try
            {
                const string root = "https://api.notion.com/v1/file_uploads";
                var upload = await Send(HttpMethod.Post, root, new {
                    mode = "single_part", filename = "vocabulary.png", content_type = "image/png"
                });
                var id = (string?)upload["id"] ?? throw new InvalidDataException();
                using var request = new HttpRequestMessage(HttpMethod.Post, $"{root}/{Uri.EscapeDataString(id)}/send");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
                request.Headers.Add("Notion-Version", "2022-06-28");
                var form = new MultipartFormDataContent();
                request.Content = form;
                var file = new ByteArrayContent(bytes);
                file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
                form.Add(file, "file", "vocabulary.png");
                using var result = await client.SendAsync(request);
                result.EnsureSuccessStatusCode();
                var sent = JObject.Parse(await result.Content.ReadAsStringAsync());
                if ((string?)sent["status"] != "uploaded" || (string?)sent["id"] != id)
                    throw new InvalidDataException();
                return new { type = "image", image = new { type = "file_upload", file_upload = new { id } } };
            }
            catch (Exception ex)
            {
                var detail = ex is HttpRequestException { StatusCode: { } status } ? $" (HTTP {(int)status})" : "";
                throw new UploadFailure($"圖片上傳失敗{detail}，尚未寫入詞條。可重試或移除圖片再儲存。", ex);
            }
        }

        public async Task<string?> InsertImageBlock(string pageId, string after, byte[] bytes)
        {
            var image = await UploadImage(bytes);
            var reply = await Send(HttpMethod.Patch, $"https://api.notion.com/v1/blocks/{pageId}/children",
                new { after, children = new[] { image } });
            return (string?)reply.SelectToken("results[0].id");
        }

        public async Task<string?> InsertPageAsync(string word, MeaningEntity meaningEntity, string tag)
        {
            var url = "https://api.notion.com/v1/pages";
            dynamic data = new ExpandoObject();
            data.parent = new
            {
                database_id = databaseId
            };
            var properties = new ExpandoObject() as IDictionary<string, Object>;

            properties["Name"] = new
            {
                title = new[]
                {
                    new
                    {
                        text = new
                        {
                            content = word
                        }
                    }
                }
            };

            properties["Updated"] = new
            {
                date = new
                {
                    start = DateTimeOffset.Now.ToString("o")
                }
            };

            if (!string.IsNullOrEmpty(tag))
            {
                // Dynamically add the Tags property
                properties["Tags"] = new
                {
                    multi_select = new[]
                    {
                        new { name = tag }
                    }
                };
            }

            data.properties = properties;
            data.children = await MediaBlocks(meaningEntity);
            data.children.Add(NotionFormatter.AddParagraph(meaningEntity.PartOfSpeech));
            if(!string.IsNullOrEmpty(meaningEntity.Pronunciation))
                data.children.Add(NotionFormatter.AddParagraph(meaningEntity.Pronunciation));
            data.children.Add(NotionFormatter.AddParagraph(meaningEntity.Meaning));
            if (!string.IsNullOrEmpty(meaningEntity.Translation))
                data.children.Add(NotionFormatter.AddParagraph(meaningEntity.Translation));
            if (!string.IsNullOrWhiteSpace(meaningEntity.Context))
            {
                data.children.Add(NotionFormatter.AddHeading2("Context"));
                data.children.Add(NotionFormatter.AddParagraph(meaningEntity.Context));
            }
            data.children.Add(NotionFormatter.AddHeading2("Collocation"));
            data.children.Add(NotionFormatter.AddBulletPoint(""));
            data.children.Add(NotionFormatter.AddHeading2("Synonym"));
            data.children.Add(NotionFormatter.AddBulletPoint(""));
            data.children.Add(NotionFormatter.AddHeading2("Related"));
            data.children.Add(NotionFormatter.AddBulletPoint(""));
            data.children.Add(
                NotionFormatter.AddHeading2(content: "example sentences", color: "blue_background")
            );
            foreach (var example in meaningEntity.Examples)
            {
                data.children.Add(NotionFormatter.AddBulletPoint(example.Trim('-').Trim(), meaningEntity.Word));
            }
            return (string?)(await Send(HttpMethod.Post, url, (object)data))["id"];
        }

        internal sealed record PageChoice(string Id, string Name, string Label)
        {
            public override string ToString() => Label;
        }

        public async Task<List<PageChoice>> FetchPages(string word)
        {
            var url = $"https://api.notion.com/v1/databases/{databaseId}/query";
            var query = new JObject
            {
                ["page_size"] = 100,
                ["filter"] = JObject.FromObject(new { property = "Name", title = new { contains = word } })
            };
            if (DictionaryIntegrator.Client.PhraseQuery.Create(word) is { } phrase)
            {
                var forms = phrase.SearchForms(word).Distinct(StringComparer.OrdinalIgnoreCase);
                query["filter"] = JObject.FromObject(new {
                    or = forms.Select(form => new { property = "Name", title = new { contains = form } })
                });
            }
            var pages = new Dictionary<string, string>();
            while (true)
            {
                var response = await Send(HttpMethod.Post, url, query);
                foreach (var page in (JArray)response["results"]!)
                {
                    var title = page["properties"]?["Name"]?["title"] as JArray;
                    var name = title == null ? "" : string.Concat(title.Select(t => (string?)t["plain_text"]));
                    pages[(string)page["id"]!] = string.IsNullOrWhiteSpace(name) ? "(未命名)" : name;
                }
                if ((bool?)response["has_more"] != true) break;
                query["start_cursor"] = (string?)response["next_cursor"]
                    ?? throw new InvalidDataException("Notion 缺少下一頁游標。");
            }

            return pages.GroupBy(pair => pair.Value, StringComparer.OrdinalIgnoreCase)
                .OrderBy(group => Algorithm.LevenshteinDistance(group.Key, word))
                .SelectMany(group => group.Select(pair => new PageChoice(pair.Key, pair.Value,
                    group.Count() == 1 ? pair.Value : $"{pair.Value} [{pair.Key[^Math.Min(8, pair.Key.Length)..]}]")))
                .ToList();
        }

        public async Task<Dictionary<string, string>> FetchPageById(string pageId, List<MediaAsset>? media = null, CancellationToken token = default, List<NoteBlock>? raw = null)
        {
            var blocks = new Dictionary<string, string>();
            string? cursor = null;
            do
            {
                var url = $"https://api.notion.com/v1/blocks/{pageId}/children?page_size=100";
                if (cursor != null) url += "&start_cursor=" + Uri.EscapeDataString(cursor);
                var page = await Send(HttpMethod.Get, url, token: token);
                foreach (var block in (JArray)page["results"]!)
                {
                    if (media != null && MediaAsset.FromBlock(block) is { } asset)
                        media.Add(asset);
                    var type = (string?)block["type"];
                    if (type == null) throw new InvalidDataException("Notion 區塊缺少類型");
                    var parts = block[type]?["rich_text"] as JArray ?? new JArray();
                    var content = string.Concat(parts.Select(t => (string?)t["plain_text"] ?? (string?)t["text"]?["content"]));
                    raw?.Add(new NoteBlock((string)block["id"]!, type, content));
                    if (!string.IsNullOrWhiteSpace(content)) blocks[(string)block["id"]!] = content;
                }
                cursor = (bool?)page["has_more"] == true ? (string?)page["next_cursor"] : null;
            } while (!string.IsNullOrEmpty(cursor));
            return blocks;
        }

        internal async Task<MediaAsset> RefreshMedia(string blockId)
        {
            var block = await Send(HttpMethod.Get, $"https://api.notion.com/v1/blocks/{Uri.EscapeDataString(blockId)}");
            return MediaAsset.FromBlock(block) ?? throw new InvalidDataException();
        }

        public async Task<string?> InsertMeaningBlock(MeaningEntity meaningEntity, string pageId, string blockId)
        {
            var url = $"https://api.notion.com/v1/blocks/{pageId}/children";
            dynamic data = new ExpandoObject();
            data.children = await MediaBlocks(meaningEntity);
            data.children.Add(NotionFormatter.AddParagraph(meaningEntity.PartOfSpeech));
            if (!string.IsNullOrEmpty(meaningEntity.Pronunciation))
                data.children.Add(NotionFormatter.AddParagraph(meaningEntity.Pronunciation));
            data.children.Add(NotionFormatter.AddParagraph(meaningEntity.Meaning));
            if (!string.IsNullOrEmpty(meaningEntity.Translation))
                data.children.Add(NotionFormatter.AddParagraph(meaningEntity.Translation));
            if (!string.IsNullOrWhiteSpace(meaningEntity.Context))
            {
                data.children.Add(NotionFormatter.AddHeading2("Context"));
                data.children.Add(NotionFormatter.AddParagraph(meaningEntity.Context));
            }
            data.children.Add(NotionFormatter.AddHeading2("Collocation"));
            data.children.Add(NotionFormatter.AddBulletPoint(""));
            data.children.Add(NotionFormatter.AddHeading2("Synonym"));
            data.children.Add(NotionFormatter.AddBulletPoint(""));
            data.children.Add(NotionFormatter.AddHeading2("Related"));
            data.children.Add(NotionFormatter.AddBulletPoint(""));
            data.children.Add(NotionFormatter.AddHeading2(content: "example sentences", color: "blue_background"));
            data.after = blockId;
            //var examples = NoteSense.Lines(newWordExamples);
            foreach (var example in meaningEntity.Examples)
            {
                data.children.Add(NotionFormatter.AddBulletPoint(example.Trim('-').Trim(), meaningEntity.Word));
            }
            return (string?)(await Send(HttpMethod.Patch, url, (object)data)).SelectToken("results[0].id");
        }

        public async Task<string?> InsertSentenceBlock(string word, string newWordExamples, string pageId, string blockId)
        {
            var url = $"https://api.notion.com/v1/blocks/{pageId}/children";
            dynamic data = new ExpandoObject();
            data.children = new List<dynamic>();
            data.after = blockId;
            var examples = NoteSense.Lines(newWordExamples);
            foreach (var example in examples)
            {
                data.children.Add(NotionFormatter.AddBulletPoint(example.Trim('-').Trim(), word));
            }
            return (string?)(await Send(HttpMethod.Patch, url, (object)data)).SelectToken("results[0].id");
        }

        public async Task EditProperties(string pageId, string newTag)
        {
            var url = $"https://api.notion.com/v1/pages/{pageId}";
            var properties = new JObject { ["Updated"] = new JObject {
                ["date"] = new JObject { ["start"] = DateTimeOffset.Now.ToString("o") }
            }};
            if (!string.IsNullOrWhiteSpace(newTag))
            {
                var page = await Send(HttpMethod.Get, url);
                if (page["properties"]?["Tags"]?["multi_select"] is not JArray tags)
                    throw new InvalidOperationException("找不到 Tags 多選欄位。");
                var names = tags.Select(t => (string)t["name"]!).Append(newTag.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase);
                properties["Tags"] = new JObject {
                    ["multi_select"] = JArray.FromObject(names.Select(name => new { name }))
                };
            }
            await Send(HttpMethod.Patch, url, new { properties });
        }
    }
}

