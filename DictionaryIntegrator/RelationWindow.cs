using DictionaryIntegrator.Notion;
using System.Diagnostics;

namespace DictionaryIntegrator;

internal sealed class RelationWindow : Form
{
    private readonly NotionClient client;
    private readonly Label title = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
        AutoEllipsis = true, ForeColor = Color.White, Padding = new Padding(10,0,0,0) };
    private readonly Label status = new() { Dock = DockStyle.Bottom, Height = 48, Padding = new Padding(10,4,8,4),
        ForeColor = Color.FromArgb(51,81,95), TextAlign = ContentAlignment.MiddleLeft };
    private readonly TreeView tree = new() { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None,
        ShowLines = false, ShowNodeToolTips = true, HideSelection = false, ItemHeight = 28, Indent = 18 };
    private readonly Button back = new() { Text = "← 返回", Dock = DockStyle.Left, Width = 75 };
    private readonly Button open = new() { Text = "Notion ↗", Dock = DockStyle.Right, Width = 86 };
    private readonly Button refresh = new() { Text = "重新整理", Dock = DockStyle.Right, Width = 85 };
    private readonly Stack<(string Id, string Name, bool Category)> history = new();
    private CancellationTokenSource? current;
    private string rootId = "";
    private sealed record Target(string Id, bool IsCategory);

    internal RelationWindow(NotionClient api)
    {
        client = api;
        Text = "QuickLookup   /   分類與關聯   ·   唯讀";
        FormBorderStyle = FormBorderStyle.SizableToolWindow;
        ShowInTaskbar = false;
        MinimumSize = new Size(285, 340);
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.FromArgb(243,247,249);
        var header = new Panel { Dock = DockStyle.Top, Height = 48, BackColor = Color.FromArgb(18,87,104) };
        header.Controls.Add(title);
        var tools = new Panel { Dock = DockStyle.Top, Height = 38, Padding = new Padding(5,3,5,3) };
        tools.Controls.AddRange(new Control[]{back, open, refresh});
        Controls.AddRange(new Control[] { tree, status, tools, header });
        back.Click += (_,_) => GoBack();
        refresh.Click += (_,_) => { client.ClearRelationNames(); Render(); };
        open.Click += (_,_) =>
        {
            if (history.TryPeek(out var node) && Guid.TryParse(node.Id, out var id))
                try { Process.Start(new ProcessStartInfo($"https://www.notion.so/{id:N}") { UseShellExecute = true }); }
                catch { status.Text = "無法開啟瀏覽器"; }
        };
        tree.AfterExpand += (_,e) => { if (e.Node != null) LoadGroup(e.Node); };
        tree.NodeMouseClick += (_,e) =>
        {
            if (e.Button != MouseButtons.Left || e.Clicks != 1 || e.X < e.Node.Bounds.Left) return;
            BeginInvoke(new Action(() => { if (e.Node.TreeView == tree) ActivateNode(e.Node); }));
        };
        tree.KeyDown += (_,e) =>
        {
            if (e.KeyCode == Keys.Enter && tree.SelectedNode != null)
            { e.SuppressKeyPress = true; ActivateNode(tree.SelectedNode); }
        };
        KeyPreview = true;
        KeyDown += (_,e) =>
        {
            if (e.KeyCode == Keys.F6 || e.KeyCode == Keys.Escape) Close();
            else if (e.Alt && e.KeyCode == Keys.Left) GoBack();
        };
        Disposed += (_,_) => { current?.Cancel(); current?.Dispose(); };
    }

    internal void Follow(NotionClient.PageChoice? word)
    {
        history.Clear();
        rootId = word?.Id ?? "";
        if (word != null) history.Push((word.Id, word.Label, false));
        Render();
    }

    private void GoBack()
    {
        if (history.Count <= 1) return;
        history.Pop();
        Render();
    }

    private void ActivateNode(TreeNode node)
    {
        if (node.Tag is NotionClient.LinkGroup) { node.Toggle(); return; }
        if (node.Tag is not Target target) return;
        if (target.IsCategory)
        {
            if (history.Any(x => x.Id == target.Id))
            {
                while (history.Peek().Id != target.Id) history.Pop();
            }
            else history.Push((target.Id, node.Text, true));
            Render();
        }
        else
        {
            using var preview = new WordPreview(client, target.Id, node.Text);
            preview.ShowDialog(this);
        }
    }

    private async void Render()
    {
        current?.Cancel();
        current?.Dispose();
        current = new CancellationTokenSource();
        var token = current.Token;
        tree.Nodes.Clear();
        back.Enabled = history.Count > 1;
        open.Enabled = refresh.Enabled = history.Count > 0;
        if (!history.TryPeek(out var item))
        {
            title.Text = "分類與關聯";
            status.Text = "查詢單字後，選取右側 Notion 詞條。";
            return;
        }
        title.Text = (item.Category ? "分類   /   " : "詞條   /   ") + item.Name;
        status.Text = "正在讀取 Notion…";
        try
        {
            var page = await client.ReadLinks(item.Id, item.Category, token);
            if (token.IsCancellationRequested) return;
            foreach (var group in page.Groups)
            {
                var section = new TreeNode($"{group.Label}   ·   {group.Ids.Length}") {
                    Tag = group, ForeColor = Color.FromArgb(18,87,104) };
                section.Nodes.Add("讀取中…");
                tree.Nodes.Add(section);
            }
            if (page.HiddenCategory)
            {
                tree.Nodes.Insert(0, new TreeNode("所屬分類  ·  無法讀取 summary") {
                    ForeColor = Color.DarkOrange, ToolTipText = "請確認 Vocabulary(summary) 已授權給 App 使用的連線" });
            }
            status.Text = page.HiddenCategory ? "請在 Vocabulary(summary) 加入 App 的 Notion 連線，再按「重新整理」。"
                : page.MissingRelation ? "缺少關聯欄位，請確認 App 的 Notion 整合可讀取兩個資料庫。"
                : page.Groups.Length == 0 ? "沒有可見的關聯。若 Notion 有內容，請確認兩庫的整合權限。"
                : "點分類查看上下層，點詞彙預覽。Alt + ← 返回";
            tree.Nodes.Cast<TreeNode>().FirstOrDefault(n => n.Tag is NotionClient.LinkGroup)?.Expand();
        }
        catch (Exception ex) { if (!token.IsCancellationRequested) status.Text = ErrorText(ex); }
    }

    internal static string ErrorText(Exception ex) => ex is HttpRequestException { StatusCode: { } code }
        ? $"Notion {(int)code}，請確認 App 連線及兩個資料庫的讀取權限。"
        : "無法讀取，請確認連線後重新整理。";

    private async void LoadGroup(TreeNode node)
    {
        if (node.Tag is not NotionClient.LinkGroup group || current == null || node.Name == "started") return;
        node.Name = "started";
        var token = current.Token;
        for (int n = 1; n < group.Ids.Length; n++)
        {
            var child = new TreeNode("讀取中…") { ForeColor = Color.Gray };
            node.Nodes.Add(child);
        }
        for (int i = 0; i < group.Ids.Length; i++)
        {
            if (token.IsCancellationRequested) return;
            var id = group.Ids[i];
            var child = node.Nodes[i];
            try
            {
                var text = await client.RelationName(id, token);
                if (token.IsCancellationRequested) return;
                child.Text = text + (id == rootId ? "  ·  目前詞條" : "");
                child.ForeColor = Color.FromArgb(32,50,61);
                child.ToolTipText = (group.Categories ? "查看分類" : "預覽詞條") + "  ·  " + id;
                child.Tag = new Target(id, group.Categories);
            }
            catch (Exception ex)
            {
                if (token.IsCancellationRequested) return;
                child.Text = "無法讀取  ·  " + id[..Math.Min(8,id.Length)];
                child.ToolTipText = status.Text = ErrorText(ex);
            }
        }
    }
}
