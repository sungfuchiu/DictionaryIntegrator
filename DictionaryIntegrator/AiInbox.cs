using DictionaryIntegrator.Entity;

namespace DictionaryIntegrator;

internal sealed class AiInbox : Form
{
    private readonly List<AiRequest> requests;
    private readonly ListBox history = new() { Dock = DockStyle.Fill, IntegralHeight = false, HorizontalScrollbar = true };
    private readonly ListBox words = new() { Dock = DockStyle.Fill, IntegralHeight = false, HorizontalScrollbar = true };
    private readonly RichTextBox details = new() { ReadOnly = true, BackColor = Color.White, Dock = DockStyle.Fill, DetectUrls = false };
    private readonly Button preview = new() { Text = "編輯並預覽", AutoSize = true };
    private AiRequest? Current => history.SelectedItem as AiRequest;
    private MeaningEntity? Selected => Current is { } r && words.SelectedIndex >= 0 ? r.Items[words.SelectedIndex] : null;

    internal AiInbox(List<AiRequest> requests, Action<AiRequest,MeaningEntity> open, Action<AiRequest> remove, Action<AiRequest> copy)
    {
        this.requests = requests;
        Text = "AI 回覆  ·  僅保留至 QuickLookup 關閉";
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96,96);
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(850,510);
        MinimumSize = new Size(650,400);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 2, RowCount = 4 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 35));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 65));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,30));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent,45));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent,55));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,44));
        Controls.Add(layout);
        layout.Controls.Add(new Label { Text = "提問紀錄", Dock = DockStyle.Fill },0,0);
        layout.Controls.Add(new Label { Text = "選擇詞義，雙擊可編輯並帶入主畫面", Dock = DockStyle.Fill },1,0);
        layout.Controls.Add(history,0,1);
        layout.SetRowSpan(history,2);
        layout.Controls.Add(words,1,1);
        layout.Controls.Add(details,1,2);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill };
        var again = new Button { Text = "複製提問", AutoSize = true };
        var forget = new Button { Text = "移除紀錄", AutoSize = true };
        actions.Controls.AddRange(new Control[] { again, forget });
        layout.Controls.Add(actions,0,3);
        layout.Controls.Add(preview,1,3);
        preview.Anchor = AnchorStyles.Right;
        again.Click += (_,_) => { if (Current is { } r) copy(r); };
        forget.Click += (_,_) => { if (Current is { } r && MessageBox.Show(this,
            "移除此筆提問及其暫存回覆？不影響 Notion。","移除紀錄",MessageBoxButtons.YesNo) == DialogResult.Yes) remove(r); };
        history.SelectedIndexChanged += (_,_) => LoadItems();
        words.SelectedIndexChanged += (_,_) => Describe();
        preview.Click += (_,_) => { if (Current is { } r && Selected is { } item) open(r,item); };
        words.DoubleClick += (_,_) => preview.PerformClick();
        RefreshList(null);
    }

    internal void RefreshList(AiRequest? select)
    {
        var old = Current;
        int index = words.SelectedIndex;
        select ??= old;
        history.BeginUpdate();
        history.Items.Clear();
        history.Items.AddRange(requests.ToArray());
        if (requests.Count > 0) history.SelectedIndex = select == null ? 0 : Math.Max(0, requests.IndexOf(select));
        else LoadItems();
        if (Current == old && index >= 0 && index < words.Items.Count) words.SelectedIndex = index;
        history.EndUpdate();
    }

    private void LoadItems()
    {
        words.Items.Clear();
        if (Current is { } r)
            foreach (var item in r.Items)
                words.Items.Add($"{(r.Saved.Contains(item) ? "已收藏" : "待確認")}     {item.Word}   ·   {item.PartOfSpeech}     {item.Translation}");
        if (words.Items.Count > 0) words.SelectedIndex = 0;
        Describe();
    }

    private void Describe()
    {
        var item = Selected;
        preview.Enabled = item != null && Current?.Saved.Contains(item) == false;
        if (Current is not { } r) { details.Text = "F2 查單字，F5 分析選取字幕。"; return; }
        var description = item == null ? (r.Received ? "無建議詞彙" : "等待回覆，請複製 ChatGPT 的答案。")
            : $"{item.Word}   {item.PartOfSpeech}\n{item.Meaning}\n{item.Translation}\n\n{item.Context}";
        details.Text = description + (r.Notes.Length == 0 ? "" : "\n\n段落說明\n" + r.Notes) + "\n\n完整例句\n" + r.Source.Example;
    }
}
