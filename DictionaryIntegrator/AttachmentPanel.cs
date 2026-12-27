using DictionaryIntegrator.Client;
using DictionaryIntegrator.Entity;
using System.Drawing.Imaging;

namespace DictionaryIntegrator;

public partial class MainForm
{
    private readonly CheckBox includeAudio = new() { Text = "存 MW 發音連結", Checked = true };
    private readonly Button pasteImage = MediaButton("貼圖 Ctrl+V");
    private readonly Button chooseImage = MediaButton("選圖");
    private readonly Button removeImage = MediaButton("移除");
    private readonly PictureBox draftImage = new() { SizeMode = PictureBoxSizeMode.Zoom,
        BackColor = Color.FromArgb(232, 239, 244), Cursor = Cursors.Hand };
    private readonly Button openArt = MediaButton("開啟原圖");
    private readonly Label draftLabel = new() { TextAlign = ContentAlignment.MiddleCenter,
        BackColor = Color.FromArgb(232, 239, 244), ForeColor = Color.FromArgb(18, 87, 104) };
    private MeaningEntity? draft;
    private CancellationTokenSource? artRequest;

    private void SetupAttachments()
    {
        includeAudio.SetBounds(11, 80, 145, 28);
        pasteImage.SetBounds(159, 80, 99, 28);
        chooseImage.SetBounds(263, 80, 65, 28);
        removeImage.SetBounds(333, 80, 65, 28);
        lbxMeaning.SetBounds(11, 114, 387, 182);
        draftImage.SetBounds(278, 114, 120, 144);
        openArt.SetBounds(278, 172, 120, 30);
        openArt.Click += async (_,_) =>
        {
            if (draft?.Artwork is MediaAsset art) await MediaReader.OpenOriginal(art, notionClient);
        };
        pnlSearch.Controls.Add(openArt);
        draftLabel.SetBounds(278, 258, 120, 38);
        pnlSearch.Controls.AddRange(new Control[] { includeAudio, pasteImage, chooseImage, removeImage, draftImage, draftLabel });
        hints.SetToolTip(includeAudio, "新增頁面或詞義時，將目前選中的 MW 發音以外部網址加入 Notion。");
        hints.SetToolTip(pasteImage, "貼上自己的圖片。預覽後按 Insert page 或 Insert meaning 才會上傳。");
        hints.SetToolTip(removeImage, "僅移除此詞義待上傳的圖片，不會刪除筆記。");
        pasteImage.Click += (_, _) => PastePicture();
        chooseImage.Click += (_, _) =>
        {
            using var open = new OpenFileDialog { Filter = "圖片|*.jpg;*.jpeg;*.png;*.gif;*.bmp" };
            if (open.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                using var image = Image.FromFile(open.FileName);
                Attach(image);
            }
            catch (Exception) { MessageBox.Show("無法讀取圖片，請選擇有效的圖片檔。"); }
        };
        removeImage.Click += (_, _) =>
        {
            if (draft == null) return;
            draft.AttachedPng = null;
            ShowAttachment(draft);
        };
        draftImage.Click += (_, _) =>
        {
            if (draftImage.Image == null) return;
            using var preview = new Form { ClientSize = new Size(740, 510), KeyPreview = true,
                Text = $"{draft?.Word}  |  {draftLabel.Text}  |  Esc 關閉", StartPosition = FormStartPosition.CenterParent };
            preview.Controls.Add(new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom,
                BackColor = Color.FromArgb(27, 33, 40), Image = draftImage.Image });
            preview.KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) preview.Close(); };
            preview.ShowDialog(this);
        };
        Disposed += (_, _) => { artRequest?.Cancel(); draftImage.Image?.Dispose(); };
        ShowAttachment(null);
    }

    private void PastePicture()
    {
        try
        {
            using var image = Clipboard.GetImage();
            if (image == null) { MessageBox.Show("剪貼簿沒有圖片，請先複製圖片或使用「選圖」。"); return; }
            Attach(image);
        }
        catch (Exception) { MessageBox.Show("無法讀取剪貼簿圖片。"); }
    }

    private void Attach(Image image)
    {
        if (draft == null || writing) return;
        if ((long)image.Width * image.Height > 32000000) { MessageBox.Show("圖片過大，請先縮小。"); return; }
        if (draft.AttachedPng != null && MessageBox.Show("取代這個詞義待上傳的圖片？", "QuickLookup",
            MessageBoxButtons.YesNo) != DialogResult.Yes) return;
        using var png = new MemoryStream();
        image.Save(png, ImageFormat.Png);
        if (png.Length > 5000000) { MessageBox.Show("轉為 PNG 後超過 5 MB，請縮小圖片再試。"); return; }
        draft.AttachedPng = png.ToArray();
        ShowAttachment(draft);
    }

    private async void ShowAttachment(MeaningEntity? item)
    {
        openArt.Visible = false;
        draft = item;
        artRequest?.Cancel();
        var old = draftImage.Image;
        draftImage.Image = null;
        old?.Dispose();
        includeAudio.Enabled = item?.Pronunciations.Count > 0;
        pasteImage.Enabled = chooseImage.Enabled = item != null;
        removeImage.Enabled = item?.AttachedPng != null;
        var visible = item?.AttachedPng != null || item?.Artwork != null;
        draftLabel.Top = draftImage.Bottom;
        draftImage.Visible = draftLabel.Visible = visible;
        int width = (visible ? draftImage.Left - 6 : rtbxSearchResult.Right) - lbxMeaning.Left;
        if (lbxMeaning.Width != width)
        {
            lbxMeaning.Width = width;
            lbxMeaning.Refresh();
        }
        if (item?.AttachedPng is byte[] png)
        {
            draftImage.Image = MediaReader.Decode(png);
            draftLabel.Text = "新增時上傳";
            return;
        }
        if (item?.Artwork is not MediaAsset art) return;
        draftLabel.Text = "載入 MW 插圖…";
        using var request = artRequest = new CancellationTokenSource();
        try
        {
            var bytes = await loadPicture(art, notionClient, request.Token);
            var bitmap = await Task.Run(() => MediaReader.Decode(bytes), request.Token);
            if (request.IsCancellationRequested) { bitmap.Dispose(); return; }
            draftImage.Image = bitmap;
            draftLabel.Text = "MW 插圖・僅預覽";
        }
        catch (Exception ex)
        {
            if (request.IsCancellationRequested) return;
            draftLabel.Text = MediaReader.Reason(ex);
            openArt.Visible = true;
            draftImage.Visible = false;
            draftLabel.Top = draftImage.Top;
        }
        finally { if (artRequest == request) artRequest = null; }
    }

    private MeaningEntity Snapshot(MeaningEntity selected)
    {
        var copy = new MeaningEntity(selected);
        if (includeAudio.Checked && mwVariants.SelectedItem is MediaAsset sound &&
            selected.Pronunciations.Contains(sound))
            copy.UsAudioUrl = sound.Url.AbsoluteUri;
        return copy;
    }
}
