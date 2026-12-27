using DictionaryIntegrator.Client;
using DictionaryIntegrator.Entity;
using DictionaryIntegrator.Notion;

namespace DictionaryIntegrator;

internal sealed class WordPreview : Form
{
    private readonly NotionClient api;
    private readonly string page;
    private readonly Label info = new() { Dock = DockStyle.Bottom, Height = 30, TextAlign = ContentAlignment.MiddleLeft };
    private readonly TextBox text = new() { ReadOnly = true, Multiline = true, Dock = DockStyle.Fill,
        ScrollBars = ScrollBars.Vertical, BackColor = Color.White, Text = "讀取中…" };
    private readonly PictureBox picture = new() { Dock = DockStyle.Top, Height = 190,
        SizeMode = PictureBoxSizeMode.Zoom, Visible = false };
    private readonly ComboBox recordings = new() { Width = 146, DropDownStyle = ComboBoxStyle.DropDownList,
        DisplayMember = nameof(MediaAsset.Label) };
    private readonly Button openImage = new() { Text = "開啟原圖", Width = 98, Visible = false };
    private readonly Button play = new() { Text = "▶ 發音", Enabled = false };
    private readonly Button previous = new() { Text = "‹", Width = 34, Enabled = false };
    private readonly Button next = new() { Text = "›", Width = 34, Enabled = false };
    private readonly PronunciationPlayer player = new();
    private readonly CancellationTokenSource lifetime = new();
    private List<MediaAsset> images = new();
    private int index, serial;

    internal WordPreview(NotionClient client, string id, string name)
    {
        api = client;
        page = id;
        Text = $"{name}   ·   唯讀預覽   |   Esc 關閉";
        ClientSize = new Size(490, 560);
        StartPosition = FormStartPosition.CenterParent;
        Padding = new Padding(10);
        KeyPreview = true;
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 34 };
        toolbar.Controls.AddRange(new Control[] {play,recordings,previous,next});
        toolbar.Controls.Add(openImage);
        openImage.Click += async (_,_) => await MediaReader.OpenOriginal(images[index],api);
        Controls.AddRange(new Control[] {text,picture,toolbar,info});
        KeyDown += (_,e) => { if (e.KeyCode == Keys.Escape) Close(); };
        Shown += LoadPreview;
        previous.Click += (_,_) => Display(-1);
        next.Click += (_,_) => Display(1);
        play.Click += Play;
        Disposed += (_,_) =>
        {
            lifetime.Cancel();
            lifetime.Dispose();
            player.Dispose();
            picture.Image?.Dispose();
        };
    }

    private async void LoadPreview(object? sender, EventArgs args)
    {
        var token = lifetime.Token;
        try
        {
            var media = new List<MediaAsset>();
            var blocks = await api.FetchPageById(page, media, token);
            if (token.IsCancellationRequested) return;
            text.Text = blocks.Count > 0 ? string.Join("\r\n\r\n", blocks.Values) : "沒有可顯示的文字";
            text.SelectionStart = 0;
            recordings.Items.AddRange(media.Where(x => x.IsAudio).DistinctBy(x => x.Url).ToArray());
            play.Enabled = recordings.Items.Count > 0;
            if (play.Enabled) recordings.SelectedIndex = 0;
            images = media.Where(x => !x.IsAudio).DistinctBy(x => x.Url).ToList();
            previous.Enabled = next.Enabled = images.Count > 1;
            picture.Visible = images.Count > 0;
            if (images.Count > 0) Display(0);
        }
        catch (Exception ex) { if (!token.IsCancellationRequested) text.Text = RelationWindow.ErrorText(ex); }
    }

    private async void Display(int step)
    {
        var token = lifetime.Token;
        openImage.Visible = false;
        var request = ++serial;
        index = (index + step + images.Count) % images.Count;
        var label = $"圖片 {index + 1} / {images.Count}";
        var old = picture.Image;
        picture.Image = null;
        old?.Dispose();
        info.Text = label + "  讀取中…";
        try
        {
            var bytes = await MediaReader.Read(images[index], api, token);
            var image = await Task.Run(() => MediaReader.Decode(bytes), token);
            if (token.IsCancellationRequested || request != serial) { image.Dispose(); return; }
            picture.Image = image;
            info.Text = label;
        }
        catch (Exception ex)
        {
            if (token.IsCancellationRequested || request != serial) return;
            info.Text = label + "  " + MediaReader.Reason(ex);
            openImage.Visible = true;
        }
    }

    private async void Play(object? sender, EventArgs args)
    {
        if (recordings.SelectedItem is not MediaAsset sound) return;
        var token = lifetime.Token;
        play.Enabled = false;
        try
        {
            var bytes = await MediaReader.Read(sound, api, token);
            if (!token.IsCancellationRequested) player.Play(bytes);
        }
        catch { if (!token.IsCancellationRequested) info.Text = "無法播放原始音訊"; }
        finally { if (!token.IsCancellationRequested) play.Enabled = true; }
    }
}
