using DictionaryIntegrator.Client;
using DictionaryIntegrator.Entity;

namespace DictionaryIntegrator;

public partial class MainForm
{
    private readonly Button mwPlay = MediaButton("▶ MW  F3");
    private readonly Button notePlay = MediaButton("▶ Notion  F4");
    private readonly ComboBox mwVariants = Variants();
    private readonly ComboBox noteVariants = Variants();
    private readonly Panel gallery = new() { BackColor = Color.FromArgb(232, 239, 244) };
    private readonly PictureBox thumb = new() { SizeMode = PictureBoxSizeMode.Zoom, Cursor = Cursors.Hand };
    private readonly Label counter = new() { TextAlign = ContentAlignment.MiddleCenter, Cursor = Cursors.Hand };
    private readonly Button openImage = MediaButton("開啟原圖");
    private Button? openLarge;
    private readonly Label imageState = new() { TextAlign = ContentAlignment.MiddleCenter };
    private readonly ToolTip hints = new();
    private readonly PronunciationPlayer player = new();
    private CancellationTokenSource? audioLoad, imageLoad;
    private Button? audioOwner;
    private List<MediaAsset> pictures = new();
    private int index;
    private Form? zoom;
    private PictureBox? large;
    private int fullListWidth;

    private static Button MediaButton(string text) => new()
    {
        Text = text, BackColor = Color.FromArgb(18, 87, 104), ForeColor = Color.White,
        FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand, Padding = Padding.Empty,
        UseVisualStyleBackColor = false, FlatAppearance = { BorderSize = 0 }
    };

    private static ComboBox Variants() => new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList, DropDownWidth = 200,
        DisplayMember = nameof(MediaAsset.Label)
    };

    // Called before the form's initial font scaling.
    private void SetupMedia()
    {
        cbxPartOfSpeech.Width = 183;
        mwPlay.SetBounds(201, 49, 92, 26);
        mwVariants.SetBounds(298, 50, 100, 24);
        lbxNotionWords.IntegralHeight = false;
        lbxNotionWords.Height = 108;
        notePlay.SetBounds(403, 163, 111, 27);
        noteVariants.SetBounds(519, 164, 58, 24);
        var links = MediaButton("分類 F6");
        links.SetBounds(583, 163, 75, 27);
        links.Click += (_, _) => ToggleRelations();
        pnlSearch.Controls.Add(links);
        hints.SetToolTip(links, "查看所選 Notion 詞條的分類與關聯 (唯讀)");
        gallery.SetBounds(664, 50, 143, 140);
        thumb.SetBounds(2, 2, 139, 109);
        imageState.SetBounds(2, 2, 139, 77);
        imageState.Cursor = Cursors.Hand;
        openImage.SetBounds(15, 80, 113, 29);
        openImage.Visible = false;
        openImage.Click += async (_,_) => await MediaReader.OpenOriginal(pictures[index], notionClient);
        gallery.Controls.Add(openImage);
        var back = MediaButton("‹");
        var next = MediaButton("›");
        back.SetBounds(2, 113, 31, 25);
        next.SetBounds(110, 113, 31, 25);
        counter.SetBounds(33, 113, 77, 25);
        gallery.Controls.AddRange(new Control[] { imageState, thumb, back, counter, next });
        pnlSearch.Controls.AddRange(new Control[] { mwPlay, mwVariants, notePlay, noteVariants, gallery });
        gallery.Visible = false;
        hints.SetToolTip(thumb, "點擊放大，方向鍵切換，Esc 關閉");
        hints.SetToolTip(counter, "放大圖片");
        hints.SetToolTip(back, "上一張");
        hints.SetToolTip(next, "下一張");
        back.Click += (_, _) => MoveImage(-1);
        next.Click += (_, _) => MoveImage(1);
        thumb.Click += (_, _) => Enlarge();
        counter.Click += (_, _) => Enlarge();
        imageState.Click += (_, _) => MoveImage(0);
        mwPlay.Click += (_, _) => Play(mwVariants, mwPlay);
        notePlay.Click += (_, _) => Play(noteVariants, notePlay);
        SetSounds(mwVariants, mwPlay, Array.Empty<MediaAsset>());
        SetSounds(noteVariants, notePlay, Array.Empty<MediaAsset>());
        Disposed += (_, _) =>
        {
            audioLoad?.Cancel();
            imageLoad?.Cancel();
            player.Dispose();
            thumb.Image?.Dispose();
            hints.Dispose();
        };
    }

    private void SetSounds(ComboBox list, Button button, IEnumerable<MediaAsset> sounds)
    {
        if (audioOwner == button)
        {
            audioLoad?.Cancel();
            player.Stop();
            audioOwner = null;
        }
        list.Items.Clear();
        foreach (var item in sounds.DistinctBy(a => a.Url)) list.Items.Add(item);
        if (list.Items.Count > 0) list.SelectedIndex = 0;
        list.Visible = list.Items.Count > 0;
        button.Enabled = list.Items.Count > 0;
        hints.SetToolTip(button, button.Enabled ? "播放選取的發音" : "沒有可用的發音");
    }

    private async void Play(ComboBox list, Button button)
    {
        if (list.SelectedItem is not MediaAsset sound) return;
        audioLoad?.Cancel();
        player.Stop();
        audioOwner = button;
        using var request = audioLoad = new CancellationTokenSource();
        var original = button == mwPlay ? "▶ MW  F3" : "▶ Notion  F4";
        button.Text = "載入中…";
        try
        {
            var bytes = await MediaReader.Read(sound, notionClient, request.Token);
            if (!request.IsCancellationRequested) player.Play(bytes);
        }
        catch (Exception error)
        {
            if (request.IsCancellationRequested || button.IsDisposed) return;
            string reason = error switch
            {
                HttpRequestException { StatusCode: System.Net.HttpStatusCode.Forbidden } => "原始音訊拒絕存取 (403)。",
                HttpRequestException { StatusCode: System.Net.HttpStatusCode.NotFound } => "原始音訊已找不到 (404)。",
                OperationCanceledException => "下載音訊逾時。",
                _ => "無法播放，請確認連線或音訊格式。"
            };
            if (button == notePlay && mwPlay.Enabled)
                reason += " 可按 F3 聽目前查詢詞的 MW 發音。";
            hints.Show(reason, button, 0, button.Height, 5000);
        }
        finally
        {
            if (audioLoad == request) audioLoad = null;
            if (!button.IsDisposed && (audioLoad == null || audioOwner != button)) button.Text = original;
        }
    }

    private void SetPageMedia(IEnumerable<MediaAsset> media, string? preferred = null)
    {
        SetSounds(noteVariants, notePlay, media.Where(x => x.IsAudio));
        pictures = media.Where(x => !x.IsAudio).DistinctBy(x => x.Url).ToList();
        index = preferred == null ? 0 : Math.Max(0, pictures.FindIndex(i => i.BlockId == preferred));
        if (fullListWidth == 0) fullListWidth = lbxNotionWords.Width;
        lbxNotionWords.Width = pictures.Count == 0 ? fullListWidth : gallery.Left - 6 - lbxNotionWords.Left;
        gallery.Visible = pictures.Count > 0;
        MoveImage(0);
    }

    private readonly Func<MediaAsset, Notion.NotionClient, CancellationToken, Task<byte[]>> loadPicture = MediaReader.Read;

    private async void MoveImage(int offset)
    {
        imageLoad?.Cancel();
        openImage.Visible = false;
        if (openLarge != null) openLarge.Visible = false;
        if (large != null) large.Image = null;
        var old = thumb.Image;
        thumb.Image = null;
        old?.Dispose();
        if (pictures.Count == 0) { zoom?.Close(); return; }
        index = (index + pictures.Count + offset) % pictures.Count;
        counter.Text = $"{index + 1} / {pictures.Count}";
        var item = pictures[index];
        imageState.Visible = true;
        imageState.Text = "載入圖片…";
        if (zoom != null) zoom.Text = "載入圖片…";
        using var request = imageLoad = new CancellationTokenSource();
        try
        {
            var bytes = await loadPicture(item, notionClient, request.Token);
            var bitmap = await Task.Run(() => MediaReader.Decode(bytes), request.Token);
            if (request.IsCancellationRequested) { bitmap.Dispose(); return; }
            thumb.Image = bitmap;
            imageState.Visible = false;
            if (large != null) large.Image = bitmap;
            if (zoom != null) zoom.Text = ZoomTitle;
        }
        catch (Exception error)
        {
            if (request.IsCancellationRequested) return;
            var reason = MediaReader.Reason(error);
            imageState.Text = $"{reason}\n點擊重試";
            hints.SetToolTip(imageState, item.Url.Host);
            openImage.Visible = true;
            if (openLarge != null) openLarge.Visible = true;
            if (zoom != null) zoom.Text = reason + "  |  ←  → 切換";
        }
        finally { if (imageLoad == request) imageLoad = null; }
    }

    private string ZoomTitle => $"{lbxNotionWords.Text}    {counter.Text}    |    ←  → 切換    Esc 關閉";

    private void Enlarge()
    {
        if (thumb.Image == null) return;
        using var window = new Form { Text = ZoomTitle, StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(780, 540), BackColor = Color.FromArgb(27, 33, 40), KeyPreview = true };
        zoom = window;
        large = new PictureBox { Image = thumb.Image, Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom };
        window.Controls.Add(large);
        openLarge = MediaButton("開啟原圖");
        openLarge.Dock = DockStyle.Bottom;
        openLarge.Height = 38;
        openLarge.Visible = false;
        openLarge.Click += async (_,_) => await MediaReader.OpenOriginal(pictures[index], notionClient);
        window.Controls.Add(openLarge);
        window.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape) window.Close();
            else if (e.KeyCode == Keys.Left) MoveImage(-1);
            else if (e.KeyCode == Keys.Right) MoveImage(1);
        };
        window.MouseWheel += (_, e) => MoveImage(e.Delta > 0 ? -1 : 1);
        window.ShowDialog(this);
        large.Image = null;
        large = null;
        openLarge = null;
        zoom = null;
    }
}
