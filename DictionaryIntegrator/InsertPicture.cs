using DictionaryIntegrator.Client;
using DictionaryIntegrator.Entity;
using DictionaryIntegrator.Notion;
using System.Drawing.Imaging;

namespace DictionaryIntegrator;

public partial class MainForm
{
    private readonly Button insertImage = MediaButton("Insert image");

    private async void InsertPicture()
    {
        if (writing) return;
        var page = loadedPage;
        var view = pageVersion;
        var original = rawNotes;
        var target = Row;
        if (page == null || target?.Sense is not NoteSense sense)
        {
            MessageBox.Show("請先在右側選取要補圖的 Notion 詞義或原始行。");
            return;
        }
        var after = manual.Checked ? target.Block?.Id : sense.ImageAfter;
        if (after == null)
        {
            MessageBox.Show("無法確定詞義邊界，請勾選「手動逐行」，選取要插入圖片的上一行。");
            return;
        }
        string location = manual.Checked ? $"第 {lbxNotionBlocks.SelectedIndex + 1} 行後 · {target.Label}"
            : $"第 {senses.IndexOf(sense) + 1} 義 · {sense.Gloss}";
        using var dialog = new PictureDialog(lbxNotionWords.Text, location, draft?.AttachedPng);
        if (dialog.ShowDialog(this) != DialogResult.OK || dialog.Png == null) return;
        if (view != pageVersion || page != loadedPage) { MessageBox.Show("頁面已切換，尚未寫入。"); return; }
        var saved = false;
        var writingStarted = false;
        writing = true;
        btnInsertPage.Enabled = btnInsertMeaning.Enabled = btnInsertSentence.Enabled = insertImage.Enabled = btnSetting.Enabled = false;
        try
        {
            var latest = new List<NoteBlock>();
            await notionClient.FetchPageById(page, raw: latest);
            if (view != pageVersion || IsDisposed) return;
            if (!latest.SequenceEqual(original))
            {
                MessageBox.Show("Notion 頁面有變動，尚未補圖。請重新選取位置。");
                await ReloadNotes(page, view, null, null);
                return;
            }
            writingStarted = true;
            var inserted = await notionClient.InsertImageBlock(page, after, dialog.Png);
            saved = true;
            if (view != pageVersion || IsDisposed) return;
            await ReloadNotes(page, view, inserted, after);
            if (view == pageVersion) Text = "已補圖 · " + lbxNotionWords.Text;
        }
        catch (NotionClient.UploadFailure ex) { MessageBox.Show(ex.Message); }
        catch (Exception ex)
        {
            MessageBox.Show((saved ? "已補圖，刷新失敗，請勿重複新增。" :
                writingStarted ? "無法確認結果，請先重新整理檢查圖片。" : "無法核對頁面，尚未寫入。")
                + Environment.NewLine + ex.Message);
        }
        finally
        {
            writing = false;
            btnInsertPage.Enabled = btnInsertMeaning.Enabled = btnInsertSentence.Enabled = insertImage.Enabled = btnSetting.Enabled = true;
        }
    }

    private sealed class PictureDialog : Form
    {
        internal byte[]? Png { get; private set; }
        private readonly PictureBox preview = new() { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom,
            BackColor = Color.FromArgb(232,239,244) };
        private readonly Button ok = new() { Text = "確認補圖", Enabled = false, DialogResult = DialogResult.OK, Width = 96, Height = 32 };

        internal PictureDialog(string word, string target, byte[]? staged)
        {
            Text = $"Insert image · {word}";
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(540,430);
            MinimumSize = new Size(470,360);
            Padding = new Padding(12);
            var info = new TextBox { Text = target, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
                Dock = DockStyle.Top, Height = 72 };
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 44, Padding = new Padding(0,5,0,0) };
            var paste = MediaButton("貼圖 Ctrl+V");
            paste.Size = new Size(112,32);
            var file = MediaButton("選擇圖片");
            file.Size = new Size(100,32);
            var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, Height = 32 };
            CancelButton = cancel;
            bar.Controls.AddRange(new Control[] { paste, file, ok, cancel });
            Controls.AddRange(new Control[] {preview,info,bar});
            paste.Click += (_,_) => Pick(true);
            file.Click += (_,_) => Pick(false);
            if (staged != null) SetPreview(staged);
            Disposed += (_,_) => preview.Image?.Dispose();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys key)
        {
            if (key != (Keys.Control | Keys.V)) return base.ProcessCmdKey(ref msg,key);
            Pick(true);
            return true;
        }

        private void SetPreview(byte[] bytes)
        {
            var image = MediaReader.Decode(bytes);
            var old = preview.Image;
            preview.Image = image;
            old?.Dispose();
            Png = bytes;
            ok.Enabled = true;
        }

        private void Pick(bool clipboard)
        {
            try
            {
                using var open = new OpenFileDialog { Filter = "圖片|*.jpg;*.jpeg;*.png;*.bmp;*.gif" };
                if (!clipboard && open.ShowDialog(this) != DialogResult.OK) return;
                using var image = clipboard ? Clipboard.GetImage() : Image.FromFile(open.FileName);
                if (image == null) { MessageBox.Show("剪貼簿沒有圖片。"); return; }
                if ((long)image.Width * image.Height > 32000000) throw new InvalidDataException();
                using var stream = new MemoryStream();
                image.Save(stream, ImageFormat.Png);
                if (stream.Length > 5000000) { MessageBox.Show("轉成 PNG 後超過 5 MB，請先縮小圖片。"); return; }
                SetPreview(stream.ToArray());
            }
            catch { MessageBox.Show("圖片過大或無法讀取，請換一張圖片。"); }
        }
    }
}
