#if OFFLINE_TEST
using DictionaryIntegrator.Entity;

namespace DictionaryIntegrator;

public partial class MainForm
{
    private void TestSenseControls()
    {
        void Check(bool ok, string name)
        {
            if (!ok) throw new Exception(name);
            Console.WriteLine("PASS " + name);
        }
        rawNotes = new()
        {
            new("p","paragraph","Noun. [C]\na journey"),
            new("h","heading_2","Collocation"), new("empty","bulleted_list_item",""),
            new("ex1","heading_2","Example sentences "), new("a","bulleted_list_item","A trip."),
            new("p2","paragraph","noun (POINT)"),new("d","paragraph","a point scored"),
            new("t","paragraph","得分"), new("ex2","heading_2","example sentences"),
            new("b","bulleted_list_item","A run. [S1E1]"), new("gap","paragraph",""),
            new("img","image",""),new("v","paragraph","verb specialized"),
            new("vd","paragraph","to operate"),new("ex3","heading_2","example sentences")
        };
        senses = NoteSense.Parse(rawNotes);
        Check(senses[0].ImageAfter=="p" && senses[1].ImageAfter=="t" && senses[2].ImageAfter=="vd",
            "image position after definition or translation, before examples");
        Check(NoteSense.Parse(new[]{new NoteBlock("1","paragraph","unknown")})[0].ImageAfter==null,
            "ambiguous sense has no automatic image position");
        Check(senses.Count == 3 && senses[0].Gloss=="a journey" && senses[1].Gloss.Contains("得分"),"collapsed bilingual senses");
        Check(senses[0].Details().All(x=>x.Id!="h"&&x.Id!="empty"),"empty headings hidden");
        Check(NoteSense.MeaningAfter(senses,"noun (playful coined term)")=="b" &&
            senses[2].Blocks[0].Id=="img","last noun before media and verb");
        Check(NoteSense.MeaningAfter(senses,"adverb")=="ex3" && senses[2].SentenceAfter=="ex3","new POS and empty example list");
        Check(senses[1].SentenceAfter=="b" && senses[1].Duplicate(new[]{"A   run. [S1E1]"}) &&
            !senses[1].Duplicate(new[]{"A run. [S1E2]"}),"append and source-aware duplicate detection");
        Check(NoteSense.Normalize("phrasal verb with pick")=="phrasal verb" &&
            NoteSense.Normalize("proper noun")=="proper noun","separate POS families");
        Check(NoteSense.Parse(new[]{new NoteBlock("1","paragraph","verb")})[0].Ambiguous,"unknown layout requires manual");
        var legacy = NoteSense.Parse(new NoteBlock[] {
            new("1","paragraph","run verb (GO QUICKLY)\n/rʌn/\nin football"),
            new("2","heading_2","example sentences"),new("3","embed",""),
            new("4","paragraph","verb specialized"),new("5","paragraph","verb specialized\nhttps://example.org\nto display"),
            new("6","heading_2","example sentences") }, "run");
        Check(legacy[0].Part=="verb" && legacy[0].Gloss=="in football" &&
            !legacy[1].Ambiguous && legacy[1].Gloss=="to display","legacy headword, repeated POS and embedded audio");
        loadedPage="test";
        _ = lbxNotionBlocks.Handle;
        RenderRows();
        Check(lbxNotionBlocks.Items.Count==3 && Row==null,"no automatic sentence target");
        lbxNotionBlocks.SelectedIndex=1;
        ToggleSense();
        Check(Row?.Sense?.Id=="ex2" && lbxNotionBlocks.Items.Count>3,"expand preserves selection");
        manual.Checked=true;
        Check(lbxNotionBlocks.Items.Count==rawNotes.Count,"manual includes media and blank blocks");
        lbxNotionBlocks.SelectedIndex=10;
        Check(Row?.Block?.Id=="gap","manual anchor by real ID");
        manual.Checked=false;
        highlighted="b";
        RenderRows("ex2","b");
        Check(Row?.Block?.Id=="b","new sentence focus");
        ClearNotes();
        loadedPage=null;
    }
}
#endif
