#if OFFLINE_TEST
using DictionaryIntegrator.Client;
using DictionaryIntegrator.Entity;
using DictionaryIntegrator.Notion;
using Newtonsoft.Json.Linq;
using System.Net;

internal static class OfflineTests
{
    private sealed class Fake : HttpMessageHandler
    {
        public readonly List<HttpMethod> Methods = new();
        public readonly Queue<(int Code, string Body)> Responses = new();
        public readonly List<(string Url, string Body)> Calls = new();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/pages/old"))
                await Task.Delay(Timeout.Infinite, token);
            Methods.Add(request.Method);
            Calls.Add((request.RequestUri!.ToString(), request.Content == null ? "" : await request.Content.ReadAsStringAsync()));
            var (code, body) = Responses.Dequeue();
            if (code == 0) throw new TaskCanceledException();
            return new HttpResponseMessage((HttpStatusCode)code) { Content = new StringContent(body) };
        }
    }
    static void Check(bool ok, string test)
    {
        if (!ok) throw new Exception(test);
        Console.WriteLine("PASS " + test);
    }
    public static async Task Main()
    {
        Check(DictionaryIntegrator.ChatBridge.IsComposer("ProseMirror ProseMirror-focused") &&
            !DictionaryIntegrator.ChatBridge.IsComposer("Search") &&
            !DictionaryIntegrator.ChatBridge.IsComposer("OtherProseMirror"), "restrict ChatGPT editor");
        Check(DictionaryIntegrator.ChatBridge.CanPaste(true, "\r\n", true, true) &&
            !DictionaryIntegrator.ChatBridge.CanPaste(true, "draft", true, true) &&
            !DictionaryIntegrator.ChatBridge.CanPaste(false, "", true, true) &&
            !DictionaryIntegrator.ChatBridge.CanPaste(true, "", false, true) &&
            !DictionaryIntegrator.ChatBridge.CanPaste(true, "", true, false), "protect draft, focus and clipboard");
        var phraseQuery = PhraseQuery.Create("set in my ways")!;
        Check(phraseQuery.Head == "set" && phraseQuery.Matches("set in our ways") &&
            phraseQuery.Matches("be set in one’s ways") && !phraseQuery.Matches("set in our seats"),
            "possessive forms and optional be");
        Check(PhraseQuery.Create("pull yourself together")!.Matches("pull themselves together")
            && PhraseQuery.Create("my ways")==null, "reflexive forms and unchanged non-phrase");
        var sample = "[{fl:'adjective',def:[{sseq:[[['sense',{dt:[['text','unrelated']]}],['sense',{dt:[['text','fixed'],['vis',[{t:'They are {phrase}set in our ways{/phrase}. [=not open to change]'}]]]}]]]}]}]";
        var match = LearnerClient.ParsePhrase(sample,"set in my ways","original subtitle",phraseQuery);
        Check(match.Count==1 && match[0].Meaning=="not open to change" && match[0].Examples.Count==2 && match[0].Examples[^1]=="original subtitle"
            && match[0].Word=="set in my ways","only matching example gloss, preserve input");
        var drop = "[{shortdef:['wrong'],dros:[{drp:'change your mind',shortdef:['reconsider']}]}]";
        Check(LearnerClient.ParsePhrase(drop,"change my mind","",PhraseQuery.Create("change my mind")!).Single().Meaning=="reconsider",
            "matched run-on only");
        var easeQuery = PhraseQuery.ForDictionary("at ease")!;
        var easeRaw = "[{hwi:{hw:'ease'},shortdef:['wrong'],dros:[{drp:'at ease',def:[{sseq:[[['sense',{dt:[['text','relaxed']]}],['sense',{dt:[['text','standing silently']]}]]]}]},{drp:'with ease',shortdef:['wrong']}]},{hwi:{hw:'ill at ease'},shortdef:['wrong']}]";
        Check(easeQuery.Head == "ease" && LearnerClient.ParsePhrase(easeRaw,"at ease","",easeQuery)
            .Select(x => x.Meaning).SequenceEqual(new[]{"relaxed","standing silently"}), "only at ease senses");
        Check(LearnerClient.ParsePhrase("[{hwi:{hw:'pick up'},shortdef:['learn']}]","pick up","",
            PhraseQuery.ForDictionary("pick up")!).Single().Meaning == "learn", "standalone phrase");
        var handler = new Fake();
        using var http = new HttpClient(handler);
        var client = new NotionClient(http, "test", "db");
        var source = new DictionaryIntegrator.NoteSource("Tarzan", "Tarzan nipples blue.", "HIMYM S1E6");
        var prompt = source.Prompt("abc");
        Check(prompt.Contains(source.Tag) && prompt.Contains(source.Sentence), "source in prompt");
        string json = "{\"word\":\"Tarzan\",\"id\":\"abc\",\"partOfSpeech\":\"proper noun\",\"meaning\":\"A character\",\"translation\":\"泰山\",\"context\":\"服裝笑點\",\"subtitle\":\"wrong\"}";
        string fence = new string((char)96, 3);
        var custom = source.Parse(fence+"json\n"+json+"\n"+fence, "abc");
        Check(DictionaryIntegrator.MainForm.MatchReply(source, "abc", json)?.Context == "服裝笑點", "matching reply");
        Check(DictionaryIntegrator.MainForm.MatchReply(source, "abc", fence+"json\n"+json+"\n"+fence)?.Word == "Tarzan", "fenced reply");
        foreach (var unrelated in new[] { "", "abc", prompt, json.Replace("Tarzan","Jane"),
            json.Replace("abc","abc123"), json.Replace("abc","ABC"), json.Replace("abc","old"), json[..40] })
            Check(DictionaryIntegrator.MainForm.MatchReply(source, "abc", unrelated) == null, "ignore unrelated clipboard");
        var whole = "\uFEFF回答如下：\r\n" + fence + "json\r\n" + json + "\r\n" + fence + "\u200B";
        Check(DictionaryIntegrator.MainForm.MatchReply(source, "abc", whole)?.Word == "Tarzan", "whole message copy");
        Check(DictionaryIntegrator.MainForm.MatchReply(source, "abc", json + json) == null, "reject multiple objects");
        var crappy = new DictionaryIntegrator.NoteSource("crappy", "", "");
        foreach (var indent in new[] { @"\&#x20; ", @"\  ", "&#x20; ", "  " })
        foreach (var count in new[] { 1, 3 })
        {
            var br = new string('\\', count) + "\r\n";
            var escaped = "{" + br + indent + "\"id\": \"e2ca5146d8\"," + br + indent +
                "\"word\": \"crappy\"," + br + indent + "\"meaning\": \"Of very poor quality or not working well.\"," +
                br + indent + "\"context\": \"爛的、差勁的 \\\"test\\\" C:\\\\temp\"" + br + "}";
            Check(DictionaryIntegrator.MainForm.MatchReply(crappy, "e2ca5146d8", escaped)?.Context ==
                "爛的、差勁的 \"test\" C:\\temp", "ChatGPT escaped copy");
            Check(crappy.Import(escaped, Array.Empty<(DictionaryIntegrator.NoteSource,string)>()).Item.Word == "crappy",
                "manual escaped copy");
        }
        var otherSource = new DictionaryIntegrator.NoteSource("ease", "at ease", "other");
        var history = new[] { (otherSource,"new"), (source,"abc") };
        Check(otherSource.Import(json, history).Source == source, "recover original after switching words");
        Check(otherSource.Import(json.Replace("abc","unknown"), history).Source == source, "allow stale id");
        Check(otherSource.Import("{word:'Tarzan',meaning:'test'}", history).Source == source, "allow absent id");
        Check(otherSource.Import("{word:'Jane',meaning:'test'}", history).Source.Example == "", "avoid unrelated subtitle");
        custom.SourceTag = source.Tag;
        custom.Examples.Add(source.Example);
        var copy = new MeaningEntity(custom);
        Check(copy.ToString().Contains("## Context") && copy.Context == "服裝笑點" && copy.SourceTag == source.Tag, "context copy and preview");
        foreach (string bad in new[]{"not json",json.Replace("Tarzan","Jane"),json.Replace("abc","other")})
        {
            try { source.Parse(bad, "abc"); throw new Exception("expected rejection"); }
            catch(FormatException) { Check(true, "reject malformed, wrong word or stale response"); }
        }
        handler.Responses.Enqueue((200,"{}"));
        handler.Responses.Enqueue((200,"{}"));
        await client.InsertPageAsync(copy.Word, copy, copy.SourceTag!);
        await client.InsertMeaningBlock(copy, "page","block");
        Check(handler.Calls[0].Body.Contains("HIMYM S1E6") && handler.Calls.All(c =>
            c.Body.Contains("Context") && c.Body.Contains("服裝笑點") && c.Body.Contains("nipples blue.[HIMYM S1E6]") && !c.Body.Contains("wrong")), "both Notion paths preserve context, original subtitle and tag");
        var entry = LearnerClient.Parse("[{'fl':'verb','shortdef':['move','operate']}]", "run", "I run.");
        Check(entry.Count == 2 && entry[1].Examples.Single() == "I run.", "Learner senses and subtitle");
        handler.Responses.Enqueue((200,"{results:[{id:'a',properties:{Name:{title:[{plain_text:'r'},{plain_text:'un'}]}}}],has_more:true,next_cursor:'cursor'}"));
        handler.Responses.Enqueue((200,"{results:[{id:'b',properties:{Name:{title:[{plain_text:'run'}]}}}],has_more:false}"));
        var pages = await client.FetchPages("run");
        Check(pages.Count == 2 && pages[0].Label != pages[1].Label && pages[1].Id=="b" &&
            handler.Calls.Last().Body.Contains("cursor"),"duplicate names, split title and page cursor");
        handler.Responses.Enqueue((200,"{results:[{id:'one',type:'paragraph',paragraph:{rich_text:[{plain_text:'verb'}]}}],has_more:true,next_cursor:'a+b'}"));
        handler.Responses.Enqueue((200,"{results:[{id:'two',type:'heading_2',heading_2:{rich_text:[{plain_text:'examples'}]}}],has_more:false}"));
        var blocks = await client.FetchPageById("b");
        Check(blocks.Count == 2 && blocks["two"]=="examples" && handler.Calls.Last().Url.Contains("a%2Bb"), "block cursor and genuine IDs");
        var sounds = LearnerClient.Parse("[{fl:'noun',hwi:{prs:[{ipa:'A',sound:{audio:'bix123'}},{ipa:'B',sound:{audio:'ggabc'}}]},shortdef:['a']},{fl:'verb',hwi:{prs:[{sound:{audio:'project01'}},{sound:{audio:'3d00001'}}]},shortdef:['b']}]", "project", "");
        Check(sounds[0].Pronunciations.Select(x => x.Url.AbsolutePath.Split('/')[^2]).SequenceEqual(new[]{"bix","gg"})
            && sounds[1].Pronunciations.Select(x => x.Url.AbsolutePath.Split('/')[^2]).SequenceEqual(new[]{"p","number"})
            && sounds[1].UsAudioUrl == "", "MW entry-specific sound folders and no implicit Notion embed");
        handler.Responses.Enqueue((200,"{results:[{id:'a',type:'embed',embed:{url:'https://dictionary.cambridge.org/test.MP3?x=1'}},{id:'b',type:'image',image:{file:{url:'https://example.org/one',expiry_time:'2024-05-01T01:01:01Z'}}}],has_more:true,next_cursor:'next'}"));
        handler.Responses.Enqueue((200,"{results:[{id:'c',type:'image',image:{external:{url:'https://example.org/image'}}},{id:'d',type:'audio',audio:{external:{url:'https://example.org/audio'}}},{id:'e',type:'embed',embed:{url:'https://example.org/test.jpg'}},{id:'f',type:'embed',embed:{url:'https://example.org/web'}}],has_more:false}"));
        var media = new List<MediaAsset>();
        var empty = await client.FetchPageById("b",media);
        Check(empty.Count == 0 && media.Count == 5 && media.Count(x=>x.IsAudio)==2 &&
            media[1].FileBlock=="b" && media[1].Expiry < DateTimeOffset.Now,"media-only pages, pagination, signed links and embeds");
        handler.Responses.Enqueue((200,"{id:'b',type:'image',image:{file:{url:'https://example.org/refreshed'}}}"));
        Check((await client.RefreshMedia("b")).Url.AbsolutePath == "/refreshed","refresh file by ID");
        handler.Responses.Enqueue((409,""));
        handler.Responses.Enqueue((200,"{}"));
        await client.InsertPageAsync("run", entry[0], "show");
        Check(handler.Calls[^1].Body == handler.Calls[^2].Body,"409 then success");
        handler.Responses.Enqueue((429,""));
        handler.Responses.Enqueue((200,"{}"));
        await client.InsertMeaningBlock(entry[0],"b","two");
        Check(handler.Calls.Last().Body.Contains("two"), "429 retry with selected block");
        handler.Responses.Enqueue((200,"{properties:{Tags:{multi_select:[{name:'show'},{name:'other'}]}}}"));
        handler.Responses.Enqueue((200,"{}"));
        await client.EditProperties("b","show");
        Check(JObject.Parse(handler.Calls.Last().Body).SelectToken("properties.Tags.multi_select")!.Count()==2,"preserve and deduplicate tags");
        for (int i=0;i<4;i++) handler.Responses.Enqueue((409,""));
        try { await client.InsertSentenceBlock("run","I run.","b","two"); throw new Exception(); }
        catch(HttpRequestException) { Check(handler.Responses.Count == 0, "bounded conflicts"); }
        handler.Responses.Enqueue((0,""));
        try { await client.InsertSentenceBlock("run","I run.","b","two"); throw new Exception(); }
        catch(TaskCanceledException) { Check(true, "no timeout replay"); }
        var artEntry = LearnerClient.Parse("[{artl:{art:{artid:'mail.eps'}},shortdef:['test']}]", "mail", "").Single();
        Check(artEntry.Artwork?.Url.AbsolutePath == "/art/ld/mail.gif" && artEntry.PictureURL == "", "artl preview separate from upload");
        artEntry.AttachedPng = new byte[] {137,80,78,71};
        artEntry.UsAudioUrl = sounds[0].Pronunciations[0].Url.AbsoluteUri;
        handler.Responses.Enqueue((200,"{id:'only'}"));
        handler.Responses.Enqueue((200,"{id:'only',status:'uploaded'}"));
        handler.Responses.Enqueue((200,"{results:[{id:'newImage'}]}"));
        var singleId = await client.InsertImageBlock("existing","translation",artEntry.AttachedPng!);
        var single = JObject.Parse(handler.Calls.Last().Body);
        Check(singleId == "newImage" && handler.Calls.Last().Url.EndsWith("/existing/children") &&
            (string?)single["after"]=="translation" && single["children"]!.Count()==1 &&
            (string?)single.SelectToken("children[0].image.file_upload.id")=="only", "insert only image after selected definition");
        Check(MediaReader.Reason(new HttpRequestException("error",null,HttpStatusCode.Forbidden)).Contains("403")
            && MediaReader.Reason(new TaskCanceledException()).Contains("逾時"),"image failure reasons");
        foreach (bool newPage in new[] {true,false})
        {
            handler.Responses.Enqueue((200,"{id:'testfile'}"));
            handler.Responses.Enqueue((200,"{id:'testfile',status:'uploaded'}"));
            handler.Responses.Enqueue((200,"{}"));
            if (newPage) await client.InsertPageAsync("mail",artEntry,"show");
            else await client.InsertMeaningBlock(artEntry,"a","b");
            var data = JObject.Parse(handler.Calls[^1].Body);
            Check(handler.Calls[^3].Url.EndsWith("/file_uploads") &&
                handler.Calls[^2].Url.EndsWith("/testfile/send") && handler.Calls[^2].Body.Contains("image/png") &&
                (string?)data.SelectToken("children[0].audio.external.url") == artEntry.UsAudioUrl &&
                (string?)data.SelectToken("children[1].image.file_upload.id") == "testfile" &&
                !data.ToString().Contains("mail.gif"), "upload and attach audio + image " + (newPage ? "page" : "meaning"));
        }
        handler.Responses.Enqueue((200,"{id:'testfile'}"));
        handler.Responses.Enqueue((413,""));
        try { await client.InsertPageAsync("mail",artEntry,""); throw new Exception(); }
        catch(NotionClient.UploadFailure) { Check(handler.Calls[^1].Url.EndsWith("/send"), "failed upload stops page creation"); }
        var ordered = LearnerClient.Parse("[{fl:'verb',def:[{sseq:[[['sense',{dt:[['text','move'],['vis',[{t:'first'},{t:'second'}]]]}]]]}]}]", "run", "last [S1E6]").Single();
        Check(ordered.Examples.SequenceEqual(new[]{"first","second","last [S1E6]"}),"dictionary order before subtitle");
        foreach (bool page in new[]{true,false})
        {
            handler.Responses.Enqueue((200,"{results:[]}"));
            if (page) await client.InsertPageAsync("run",ordered,"");
            else await client.InsertMeaningBlock(ordered,"page","anchor");
            var children = (JArray)JObject.Parse(handler.Calls.Last().Body)["children"]!;
            Check(children.Last!.ToString().Contains("last [S1E6]") && children[children.Count - 2].ToString().Contains("second"),
                page ? "page ends with subtitle" : "added meaning ends with subtitle");
        }
        var existing = NoteSense.Parse(new[]{new NoteBlock("pos","paragraph","verb"),
            new NoteBlock("heading","heading_2","example sentences"),new NoteBlock("a","bulleted_list_item","first"),
            new NoteBlock("b","bulleted_list_item","second")}).Single();
        handler.Responses.Enqueue((200,"{results:[]}"));
        await client.InsertSentenceBlock("run","last [S1E6]","page",existing.SentenceAfter!);
        Check((string?)JObject.Parse(handler.Calls.Last().Body)["after"]=="b","append after final existing example");
        var before = handler.Methods.Count;
        const string root = "{properties:{Name:{title:[{plain_text:'run'}]},Summary:{relation:[{id:'word'}]},summary:{relation:[{id:'sport'}]},Related:{relation:[{id:'runny'}]}}}";
        handler.Responses.Enqueue((200,root));
        var links = await client.ReadLinks("run",false);
        Check(links.Groups.Single(g=>g.Categories).Ids.Single()=="sport" && links.Groups.Count(g=>!g.Categories)==2,
            "Summary and summary mapped separately");
        handler.Responses.Enqueue((200,"{properties:{Name:{title:[{plain_text:'sport'}]},parent:{relation:[{id:'a'},{id:'b'}]},children:{relation:[{id:'c'}]},'😎 Vocabulary':{id:'xy%3F',relation:[{id:'one'}],has_more:true}}}"));
        handler.Responses.Enqueue((200,"{results:[{relation:{id:'one'}}],has_more:true,next_cursor:'a+b'}"));
        handler.Responses.Enqueue((200,"{results:[{relation:{id:'two'}}],has_more:false}"));
        var sport = await client.ReadLinks("sport",true);
        Check(sport.Groups.Length==3 && sport.Groups.First().Ids.Length==2 &&
            sport.Groups.Last().Ids.SequenceEqual(new[]{"one","two"}) && !sport.MissingRelation &&
            handler.Calls.Last().Url.Contains("a%2Bb"),"multiple parents, children, direct members and paging");
        Check(await client.RelationName("sport",default)=="sport","title from page cache");
        handler.Responses.Enqueue((200,"{properties:{Name:{title:[{plain_text:'other'}]}}}"));
        Check((await client.ReadLinks("other",false)).MissingRelation,"missing integration property");
        const string noCategory = "{properties:{summary:{relation:[]},Antonym:{relation:[{id:'one'},{id:'two'}]}}}";
        handler.Responses.Enqueue((200,noCategory));
        handler.Responses.Enqueue((200,"{properties:{Summary:{relation:{database_id:'db'}}}}"));
        var hidden = await client.ReadLinks("chase",false);
        Check(hidden.HiddenCategory && hidden.Groups.Single().Ids.Length == 2,"hidden cross-database relation retains antonyms");
        client.ClearRelationNames();
        handler.Responses.Enqueue((200,noCategory));
        handler.Responses.Enqueue((200,"{properties:{Summary:{relation:{database_id:'db'}},summary:{relation:{database_id:'category'}}}}"));
        Check(!(await client.ReadLinks("empty",false)).HiddenCategory,"refresh distinguishes empty from inaccessible");
        handler.Responses.Enqueue((200,root));
        handler.Responses.Enqueue((200,"{properties:{Name:{title:[{plain_text:'sport'}]}}}"));
        DictionaryIntegrator.MainForm.TestMedia(client, media, sounds[0]);
        Check(handler.Methods.Skip(before).All(x=>x==HttpMethod.Get) && handler.Responses.Count==0,"relations read only");
        handler.Responses.Enqueue((200,"{results:[],has_more:false}"));
        await client.FetchPages("set in my ways");
        Check(handler.Calls.Last().Body.Contains("set in their ways") && handler.Calls.Last().Body.Contains("set in one's ways"),"Notion variants in one request");
        if (Environment.GetEnvironmentVariable("QL_SKIP_DPAPI") == "1") return;
        var settings = new DictionaryIntegrator.Properties.Settings();
        settings.SetNotionKey("example-only");
        Check(settings.ApiKey == "" && settings.NotionSecret != "example-only" && settings.ReadNotionKey()=="example-only","Notion protected roundtrip without saving");
    }
}
#endif



