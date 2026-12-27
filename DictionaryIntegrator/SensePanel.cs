using DictionaryIntegrator.Entity;
using DictionaryIntegrator.Notion;

namespace DictionaryIntegrator;

public partial class MainForm
{
    private sealed record NoteRow(NoteSense? Sense, NoteBlock? Block, string Label)
    {
        public bool Header => Block == null;
        public override string ToString() => Label;
    }

    private readonly CheckBox manual = new() { Text = "手動逐行" };
    private readonly CheckBox locate = new() { Text = "定位詞性", Checked = true };
    private readonly Button expand = MediaButton("全展開");
    private readonly Button collapse = MediaButton("全收合");
    private readonly Label position = new() { AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
    private List<NoteBlock> rawNotes = new();
    private List<NoteSense> senses = new();
    private readonly HashSet<string> expanded = new();
    private string? highlighted;
    private bool rebuilding;
    private NoteRow? Row => lbxNotionBlocks.SelectedItem as NoteRow;

    private void SetupSenses()
    {
        manual.SetBounds(403, 195, 93, 28);
        locate.SetBounds(497, 195, 93, 28);
        expand.SetBounds(595, 195, 76, 28);
        collapse.SetBounds(676, 195, 76, 28);
        var refresh = MediaButton("刷新");
        refresh.SetBounds(757, 195, 50, 28);
        lbxNotionBlocks.HorizontalScrollbar = false;
        lbxNotionBlocks.IntegralHeight = false;
        lbxNotionBlocks.SetBounds(403, 229, 404, 261);
        position.SetBounds(403, 491, 404, 28);
        btnInsertMeaning.SetBounds(403, 521, 132, 34);
        btnInsertSentence.SetBounds(540, 521, 138, 34);
        insertImage.SetBounds(683, 521, 124, 34);
        pnlSearch.Controls.Add(insertImage);
        hints.SetToolTip(insertImage, "在已選的 Notion 詞義下方補圖。手動模式插在所選行後。");
        insertImage.Click += (_, _) => InsertPicture();
        pnlSearch.Controls.AddRange(new Control[] {manual, locate, expand, collapse, refresh, position});
        hints.SetToolTip(manual, "保留原始順序，選一行後，兩個新增按鈕都會插在它下方。");
        hints.SetToolTip(locate, "選取字典詞義時捲到相同詞性，不會自動選取例句目標。");
        hints.SetToolTip(lbxNotionBlocks, "單擊選詞義，按左側箭頭或 Enter 展開／收合，雙擊可查看完整文字。");
        refresh.Click += (_,_) => lbxNotionWords_SelectedIndexChanged(this, EventArgs.Empty);
        manual.CheckedChanged += (_,_) =>
        {
            expand.Enabled = collapse.Enabled = locate.Enabled = !manual.Checked;
            RenderRows(manual.Checked ? null : Row?.Sense?.Id, manual.Checked ? Row?.Block?.Id : null);
        };
        locate.CheckedChanged += (_,_) => LocatePart();
        expand.Click += (_,_) => { expanded.UnionWith(senses.Select(x=>x.Id)); RenderRows(Row?.Sense?.Id); };
        collapse.Click += (_,_) => { expanded.Clear(); RenderRows(Row?.Sense?.Id); };
        lbxNotionBlocks.SelectedIndexChanged += (_,_) => { if (!rebuilding) UpdatePosition(); };
        lbxNotionBlocks.MouseClick += (_,e) =>
        {
            if (!manual.Checked && e.X < 36 && lbxNotionBlocks.IndexFromPoint(e.Location) >= 0) ToggleSense();
        };
        lbxNotionBlocks.KeyDown += (_,e) =>
        {
            if (!manual.Checked && e.KeyCode == Keys.Enter) { ToggleSense(); e.SuppressKeyPress = true; }
        };
        lbxNotionBlocks.MouseDoubleClick += (_,e) =>
        {
            if (e.X < 36 || Row == null) return;
            if (Row.Header) ToggleSense();
            else MessageBox.Show(Row.Label, "Notion");
        };
        UpdatePosition();
    }

    private void ClearNotes()
    {
        rawNotes = new();
        senses = new();
        expanded.Clear();
        highlighted = null;
        RenderRows();
    }

    private void ToggleSense()
    {
        if (Row?.Sense is not NoteSense s) return;
        if (!expanded.Add(s.Id)) expanded.Remove(s.Id);
        RenderRows(s.Id);
    }

    private void RenderRows(string? selected = null, string? block = null)
    {
        var list = lbxNotionBlocks;
        rebuilding = true;
        list.BeginUpdate();
        try
        {
            list.Items.Clear();
            int index = -1;
            foreach (var s in senses)
            {
                if (!manual.Checked)
                {
                    var pos = s.Part.Length > 0 ? s.Part.ToUpperInvariant() : "未標詞性";
                    var label = (expanded.Contains(s.Id) ? "▼  " : "▶  ") + pos + $"    ·    {s.Examples.Length} 例句"
                        + (s.Ambiguous ? "    ·    請核對" : "") + "\n" + s.Gloss;
                    int at = list.Items.Add(new NoteRow(s, null, label));
                    if (s.Id == selected) index = at;
                    if (!expanded.Contains(s.Id)) continue;
                }
                foreach (var b in manual.Checked ? s.Blocks : s.Details())
                {
                    int at = list.Items.Add(new NoteRow(s, b, (b.Bullet ? "•  " : "") + b.Label));
                    if (b.Id == block) index = at;
                }
            }
            list.SelectedIndex = index;
            if (index >= 0) list.TopIndex = Math.Max(0,index-1);
        }
        finally { list.EndUpdate(); rebuilding = false; }
        UpdatePosition();
    }

    private void UpdatePosition()
    {
        var pos = NoteSense.Normalize(draft?.PartOfSpeech ?? "");
        var target = NoteSense.MeaningAfter(senses,pos);
        position.Text = loadedPage == null ? "選取 Notion 詞條後顯示詞義"
            : manual.Checked ? (Row == null ? "選取原始區塊，指定插入位置" : $"手動 · 插在第 {lbxNotionBlocks.SelectedIndex+1} 行之後")
            : (target == null ? "新義：請選字典義或手動指定" :
                senses.Any(s=>s.Part==pos) ? $"新義：最後一個 {pos} 後" : "新義：頁末")
                + (Row?.Sense is NoteSense s ? $"   /   例句：第 {senses.IndexOf(s)+1} 義末尾" : "   /   加例句請先選一義");
        hints.SetToolTip(position, position.Text);
    }

    private void LocatePart()
    {
        UpdatePosition();
        if (!locate.Checked || manual.Checked || draft == null || Row != null) return;
        var pos = NoteSense.Normalize(draft.PartOfSpeech);
        if (pos.Length == 0) return;
        for (int i=0;i<lbxNotionBlocks.Items.Count;i++)
            if (lbxNotionBlocks.Items[i] is NoteRow r && r.Header && r.Sense?.Part == pos)
            { lbxNotionBlocks.TopIndex = i; break; }
    }

    private static Color Accent(string? part) => part switch
    {
        "noun" or "proper noun" => Color.FromArgb(30, 97, 165),
        "verb" => Color.FromArgb(12, 115, 87),
        "adjective" => Color.FromArgb(166, 80, 12),
        "adverb" => Color.FromArgb(105, 69, 161),
        "phrasal verb" => Color.FromArgb(142, 104, 6),
        "idiom" => Color.FromArgb(168, 52, 76),
        "phrase" => Color.Sienna,
        _ => Color.FromArgb(65, 84, 104)
    };

    private const TextFormatFlags WrapNote = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix |
        TextFormatFlags.TextBoxControl | TextFormatFlags.EndEllipsis;
    private void lbxNotionBlocks_MeasureItem(object sender, MeasureItemEventArgs e)
    {
        var list = lbxNotionBlocks;
        if (e.Index < 0 || e.Index >= list.Items.Count || list.Items[e.Index] is not NoteRow r) return;
        var width = Math.Max(50,list.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 32);
        int h = TextRenderer.MeasureText(e.Graphics,r.Label,list.Font,new Size(width, 10000), WrapNote).Height;
        e.ItemHeight = Math.Clamp(h + (r.Header ? 24 : 10), 24, 240);
    }

    private void lbxNotionBlocks_DrawItem(object sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= lbxNotionBlocks.Items.Count || lbxNotionBlocks.Items[e.Index] is not NoteRow r) return;
        var area = e.Bounds;
        e.Graphics.FillRectangle(Brushes.White,area);
        if (r.Header) { area.Y += 6; area.Height -= 8; }
        var accent = Accent(r.Sense?.Part);
        bool selected = (e.State & DrawItemState.Selected) != 0;
        bool recent = highlighted != null && (r.Block?.Id == highlighted || r.Header && r.Sense!.Blocks.Any(b=>b.Id==highlighted));
        using var fill = new SolidBrush(recent ? Color.FromArgb(255,237,166) :
            selected ? Color.FromArgb(198,228,243) : r.Header ? Color.FromArgb(240,245,249) : Color.White);
        e.Graphics.FillRectangle(fill,area);
        using var marker = new SolidBrush(accent);
        if (r.Header || selected) e.Graphics.FillRectangle(marker,area.X,area.Y,4,area.Height);
        area.Inflate(r.Header ? -10 : -14, r.Header ? -7 : -4);
        TextRenderer.DrawText(e.Graphics,r.Label,lbxNotionBlocks.Font,area,
            r.Header || r.Block?.Heading == true ? accent : Color.FromArgb(33,48,58),WrapNote);
        if (selected) e.DrawFocusRectangle();
    }
}
