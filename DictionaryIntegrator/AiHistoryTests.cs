#if OFFLINE_TEST
using Newtonsoft.Json.Linq;

namespace DictionaryIntegrator;
public partial class MainForm
{
    private void TestAiHistory()
    {
        var text = ConvertToNotionFormat("1\n00:00:02 --> 00:00:03\n<i>First line.</i>\nSecond line.", false);
        var source = new NoteSource("", selectedSentence, "HIMYM S1E6");
        var batch = new AiRequest(source, true);
        var single = new AiRequest(new NoteSource("work", "Different scene", "S2"), false);
        requests.AddRange(new[] { single, batch });
        if (source.Sentence != "First line. Second line." || !batch.Prompt.Contains(source.Sentence) ||
            !batch.Prompt.Contains(batch.Id)) throw new Exception("selection or prompt");
        var answer = new JObject { ["id"] = batch.Id, ["notes"] = "語氣", ["items"] = new JArray(
            new JObject { ["word"]="at ease", ["partOfSpeech"]="phrase", ["meaning"]="relaxed" },
            new JObject { ["word"]="work", ["partOfSpeech"]="verb", ["meaning"]="succeed" }) };
        AcceptReply(answer.ToString(), false);
        if (single.Received || batch.Items.Count != 2 || batch.Items.Any(x => x.Examples.Single() != source.Example ||
            x.SourceTag != source.Tag) || batch.Notes != "語氣") throw new Exception("batch source");
        batch.Saved.Add(batch.Items[0]);
        AcceptReply(answer.ToString(), false);
        if (!batch.Saved.Contains(batch.Items[0]) || batch.Saved.Contains(batch.Items[1])) throw new Exception("per item saved");
        AcceptReply(new JObject { ["id"]=single.Id, ["word"]="work", ["meaning"]="operate" }.ToString(), false);
        if (single.Items.Single().Examples.Single() != "Different scene[S2]" || inbox != null)
            throw new Exception("out-of-order replies");
        var invalid = new AiRequest(source, true);
        ((JArray)answer["items"]!).Add(new JObject());
        try { invalid.Receive(answer); throw new Exception("invalid batch accepted"); } catch (FormatException) { }
        if (invalid.Received || invalid.Items.Count != 0) throw new Exception("partial result");
        using var list = new AiInbox(requests, (_,_)=>{}, _=>{}, _=>{});
        list.RefreshList(batch);
        requests.Clear();
        list.RefreshList(null);
        UpdateInbox();
        selectedSentence = "";
        Console.WriteLine("PASS AI history: full selection, out-of-order, no duplicates, atomic parse, inbox refresh");
    }
}
#endif
