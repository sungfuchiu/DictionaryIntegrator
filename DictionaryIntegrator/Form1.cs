using System.Text.RegularExpressions;
using DictionaryIntegrator.Utility;
using DictionaryIntegrator.Notion;
using DictionaryIntegrator.Client;
using System.ComponentModel;
using System.Windows.Forms;
using System.Security.Policy;
using System.Linq;
using static System.Windows.Forms.VisualStyles.VisualStyleElement;
using System.Data;
using System.Reflection;
using DictionaryIntegrator.Entity;
using System.Collections.Generic;

namespace DictionaryIntegrator
{
    public partial class MainForm : Form
    {
        string subtitlesFileName = Path.Combine(AppContext.BaseDirectory,"temp_subtitles.txt");
        string tagFileName = Path.Combine(AppContext.BaseDirectory,"tag.txt");
        string savedSubtitles = "";
        string suffix = string.Empty;
        string tag = string.Empty;
        string tempExample = string.Empty;
        int subtitlesPreviousHighlightStart = 0;
        int subtitlesPreviousHighlightLength = 0;
        int searchResultPreviousHighlightStart = 0;
        int searchResultPreviousHighlightLength = 0;
        NotionClient notionClient;
        string subtitleExample = "";
        Dictionary<string, List<MeaningEntity>> contentCategorizedByPartOfSpeech = new();
        Dictionary<PictureBox, int> pictureBoxOffCounters = new();
        Dictionary<int, MeaningEntity> meaningDictionary = new();
        string cambridgeChineseUrl = "https://dictionary.cambridge.org/dictionary/english-chinese-traditional/";
        enum pictureBoxToggle { On, Off };
        public MainForm()
        {
            InitializeComponent(); ShowDictionarySetting();
            readData();
            notionWordsLoadingPic.Hide();
            notionBlockLoadingPic.Hide();
            notionClient = new NotionClient();
        }

        private void readData()
        {
            try
            {
                if (File.Exists(subtitlesFileName))
                {
                    savedSubtitles = File.ReadAllText(subtitlesFileName);
                    rtbxSubtitles.Text = savedSubtitles;
                }
                if (File.Exists(tagFileName))
                {
                    tbxTag.Text = File.ReadAllText(tagFileName);
                    tag = tbxTag.Text;
                    setSuffix();
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error: {ex.Message}");
            }
        }

        private int version;
        private RelationWindow? relations;

        private void ToggleRelations()
        {
            if (relations is { IsDisposed: false }) { relations.Close(); return; }
            var area = Screen.FromControl(this).WorkingArea;
            var width = Math.Min(area.Width, 345 * DeviceDpi / 96);
            var height = Math.Min(area.Height, Height);
            int x = Right + width <= area.Right ? Right :
                Left - width >= area.Left ? Left - width : area.Right - width;
            relations = new RelationWindow(notionClient) {
                Bounds = new Rectangle(x, Math.Clamp(Top, area.Top, area.Bottom - height), width, height)
            };
            relations.Show(this);
            relations.Follow(lbxNotionWords.SelectedItem as NotionClient.PageChoice);
        }

        private void FollowRelations()
        {
            if (relations is { IsDisposed: false })
                relations.Follow(lbxNotionWords.SelectedItem as NotionClient.PageChoice);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape && replyTimer != null)
            {
                StopReplyListener();
                Text = "已暫停自動接收，可用 Import AI 或 F7 重新複製提問";
                return true;
            }
            if (keyData == (Keys.Control | Keys.V) && draft != null && !writing)
            {
                try
                {
                    if (Clipboard.ContainsImage() && !Clipboard.ContainsText())
                    {
                        PastePicture();
                        return true;
                    }
                }
                catch (System.Runtime.InteropServices.ExternalException) { }
            }
            if (keyData == Keys.F5) { if ((msg.LParam.ToInt64() & (1L << 30)) == 0) Analyze(); return true; }
            if (keyData == Keys.F7) { OpenInbox(); return true; }
            if (keyData == Keys.F6) { ToggleRelations(); return true; }
            if (keyData == Keys.F3) { mwPlay.PerformClick(); return true; }
            if (keyData == Keys.F4) { notePlay.PerformClick(); return true; }
            if (keyData == Keys.F2)
            {
                if (!openingChat && !writing && (msg.LParam.ToInt64() & (1L << 30)) == 0)
                    AskChat();
                return true;
            }
            if (keyData != (Keys.Shift | Keys.F2)) return base.ProcessCmdKey(ref msg, keyData);
            try
            {
                var term = Uri.EscapeDataString(tbxWord.Text.Trim().ToLowerInvariant().Replace(" ", "-"));
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(cambridgeChineseUrl + term) { UseShellExecute = true });
            }
            catch (Exception ex) { MessageBox.Show(ex.Message); }
            return true;
        }

        private async Task LookupNotes(string word, int id)
        {
            if (!notionClient.Ready)
            {
                lbxNotionWords.DataSource = new[] { "請至設定確認 Notion 金鑰和資料庫" };
                return;
            }
            try
            {
                var pages = await notionClient.FetchPages(word);
                if(id != version) return;
                lbxNotionWords.DataSource = pages.Count == 0 ? new[] { "沒有符合的筆記" } : pages;
            }
            catch(Exception ex)
            {
                if(id == version) lbxNotionWords.DataSource = new[] { "Notion: " + ex.Message };
            }
        }

        private void ShowDictionarySetting()
        {
            Text = (string.IsNullOrEmpty(Properties.Settings.Default.LearnerSecret)
                ? "Free Dictionary API" : "Merriam-Webster Learner’s（待查詢）") + "  |  F2 ChatGPT  |  Shift+F2 Cambridge 繁中網頁";
        }

        private async void btnSearch_Click(object sender, EventArgs e)
        {
            var word = tbxWord.Text.Trim();
            if(word.Length == 0) return;
            pageVersion++;
            notionBlockLoadingPic.Hide();
            var id = ++version;
            queriedWord = word;
            loadedPage = null;
            SetPageMedia(Array.Empty<MediaAsset>());
            SetSounds(mwVariants, mwPlay, Array.Empty<MediaAsset>());
            ShowAttachment(null);
            var request = ++dictionaryRequest;
            contentCategorizedByPartOfSpeech.Clear();
            var sentence = subtitleExample;
            lbxNotionWords.DataSource = null;
            ClearNotes();
            cbxPartOfSpeech.DataSource = null;
            lbxMeaning.DataSource = null;
            meaningDictionary.Clear();
            rtbxSearchResult.Text = "查詢中…";
            _ = LookupNotes(word,id);
            Text = "查詢中…";
            var (items, title, message) = await DictionaryLookup.Lookup(word, sentence);
            if (id != version || IsDisposed) return;
            if (request != dictionaryRequest) return;
            Text = title;
            if(items.Count == 0) { rtbxSearchResult.Text = message; return; }
            contentCategorizedByPartOfSpeech = items.GroupBy(x=>x.PartOfSpeech).ToDictionary(g=>g.Key,g=>g.ToList());
            cbxPartOfSpeech.DataSource = contentCategorizedByPartOfSpeech.Keys.ToList();
        }
        private void btnCopy_Click(object sender, EventArgs e)
        {
            if (!string.IsNullOrWhiteSpace(subtitleExample)) Clipboard.SetText(subtitleExample);
        }

        private void rtbxSubtitles_Leave(object sender, EventArgs e)
        {
            if (savedSubtitles != rtbxSubtitles.Text)
            {
                try
                {
                    if (rtbxSubtitles.SelectionLength == 0)
                        rtbxSubtitles.Text = StripExtraNewLine(rtbxSubtitles.Text);
                    File.WriteAllText(subtitlesFileName, rtbxSubtitles.Text);
                    savedSubtitles = rtbxSubtitles.Text;
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Error: {ex.Message}");
                }
            }
        }
        private string StripExtraNewLine(string input)
        {
            string removeNewLine = Regex.Replace(input, @"(\r\n|\r|\n){2,}", Environment.NewLine);
            return removeNewLine;
        }

        private void MainForm_FormClosing(object sender, FormClosingEventArgs e)
        {
            if (writing && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                MessageBox.Show("正在寫入 Notion，請稍後再關閉。");
                return;
            }
            version++;
            pageVersion++;
            int scrollPos = NativeMethods.GetScrollPos(rtbxSubtitles.Handle, NativeMethods.SB_VERT);
            Properties.Settings.Default.ScoreBarLocationY = scrollPos;
            Properties.Settings.Default.Save();
        }

        private void MainForm_Load(object sender, EventArgs e)
        {
            int savedScrollPos = Properties.Settings.Default.ScoreBarLocationY;
            NativeMethods.SetScrollPos(rtbxSubtitles.Handle, NativeMethods.SB_VERT, savedScrollPos, true);
            rtbxSubtitles.SelectionStart = savedScrollPos;
            rtbxSubtitles.ScrollToCaret();
        }

        private string queriedWord = "";
        private string? loadedPage;
        private int pageVersion;
        private bool writing;

        private async void btnInsert_Click(object sender, EventArgs e) => await SaveNote(SaveKind.Page);
        private async void btnInsertMeaning_Click(object sender, EventArgs e) => await SaveNote(SaveKind.Meaning);
        private async void btnInsertSentence_Click(object sender, EventArgs e) => await SaveNote(SaveKind.Sentence);
        private enum SaveKind { Page, Meaning, Sentence }

        private async Task SaveNote(SaveKind kind)
        {
            if (writing) return;
            if (!notionClient.Ready) { MessageBox.Show("請先設定 Notion。"); return; }
            var word = tbxWord.Text.Trim();
            if (word.Length == 0 || word != queriedWord) { MessageBox.Show("請先查詢目前的詞。"); return; }
            var page = loadedPage;
            var view = pageVersion;
            var notes = rawNotes;
            var chosen = Row?.Sense;
            string? block = manual.Checked ? Row?.Block?.Id : null;
            if (kind != SaveKind.Page && (page == null || manual.Checked && block == null))
            {
                MessageBox.Show("請先選取 Notion 詞條，手動模式下請指定插入行。");
                return;
            }
            MeaningEntity? original = null;
            MeaningEntity? meaning = null;
            if (kind != SaveKind.Sentence)
            {
                if (lbxMeaning.SelectedValue is not int key || !meaningDictionary.TryGetValue(key, out var selected))
                {
                    MessageBox.Show("請先選取詞義。");
                    return;
                }
                original = selected;
                meaning = Snapshot(selected);
            }
            var sentence = string.IsNullOrWhiteSpace(rtbxSearchResult.SelectedText)
                ? subtitleExample : rtbxSearchResult.SelectedText;
            if (kind == SaveKind.Sentence && string.IsNullOrWhiteSpace(sentence))
            {
                MessageBox.Show("請先選取例句。");
                return;
            }
            if (kind != SaveKind.Page)
            {
                if (!manual.Checked)
                    block = kind == SaveKind.Meaning
                        ? NoteSense.MeaningAfter(senses, meaning!.PartOfSpeech)
                        : chosen?.SentenceAfter;
                if (block == null)
                {
                    MessageBox.Show(kind == SaveKind.Sentence && chosen == null
                        ? "請先點選要加入例句的詞義，不必展開。"
                        : "無法確認詞性或詞義邊界。請勾選「手動逐行」，選取要插入的位置。");
                    return;
                }
                if (kind == SaveKind.Sentence)
                {
                    var lines = NoteSense.Lines(sentence);
                    if (lines.Length == 0) { MessageBox.Show("沒有可加入的例句。"); return; }
                    if (chosen != null && chosen.Duplicate(lines) &&
                        MessageBox.Show("這個詞義已有相同例句，仍要再加入嗎？", "例句重複",
                            MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2)
                            != DialogResult.Yes) return;
                }
            }
            var sourceDraft = draft;
            var currentTag = meaning?.SourceTag ?? tag;
            var saved = false;
            var id = version;
            var client = notionClient;
            writing = true;
            btnInsertPage.Enabled = btnInsertMeaning.Enabled = btnInsertSentence.Enabled = insertImage.Enabled = btnSetting.Enabled = false;
            try
            {
                if (kind == SaveKind.Page)
                {
                    var newPage = await client.InsertPageAsync(word, meaning!, currentTag);
                    saved = true;
                    if (id == version && view == pageVersion && newPage != null && !IsDisposed)
                    {
                        var pages = lbxNotionWords.Items.OfType<NotionClient.PageChoice>().ToList();
                        var added = new NotionClient.PageChoice(newPage, word, word + "  ·  新增");
                        pages.Insert(0, added);
                        lbxNotionWords.DataSource = pages;
                        lbxNotionWords.SelectedItem = added;
                    }
                }
                else
                {
                    var latest = new List<NoteBlock>();
                    try { await client.FetchPageById(page!, raw: latest); }
                    catch (Exception) { MessageBox.Show("無法核對 Notion 頁面，尚未寫入。請確認連線。"); return; }
                    if (id != version || view != pageVersion || IsDisposed) return;
                    if (!notes.SequenceEqual(latest))
                    {
                        await ReloadNotes(page!, view, null, null);
                        MessageBox.Show("Notion 內容已變動，尚未寫入。請重新確認位置。");
                        return;
                    }
                    var inserted = kind == SaveKind.Meaning
                        ? await client.InsertMeaningBlock(meaning!, page!, block!)
                        : await client.InsertSentenceBlock(word, sentence, page!, block!);
                    saved = true;
                    try { await client.EditProperties(page!, currentTag); }
                    catch (Exception ex)
                    {
                        MessageBox.Show("內容已存，屬性更新失敗，請勿重複新增。\n" + ex.Message);
                    }
                    if (id == version && view == pageVersion && !IsDisposed)
                        await ReloadNotes(page!, view, inserted, block);
                }
                if (id == version) Text = $"{word} 已存入 Notion  |  F2 ChatGPT  |  Shift+F2 Cambridge 繁中網頁";
            }
            catch (NotionClient.UploadFailure ex) { MessageBox.Show(ex.Message); }
            catch (Exception ex)
            {
                MessageBox.Show(word + (saved ? " 內容已存，但刷新失敗。請按刷新，勿重複新增。"
                    : " 無法確認寫入結果，重試前請先核對 Notion。") + Environment.NewLine + ex.Message);
            }
            finally
            {
                if (saved && original != null && !IsDisposed)
                {
                    foreach (var request in requests.Where(r => r.Items.Contains(original))) request.Saved.Add(original);
                    UpdateInbox();
                }
                if (saved && meaning?.AttachedPng != null && sourceDraft != null &&
                    sourceDraft.AttachedPng == meaning.AttachedPng)
                {
                    sourceDraft.AttachedPng = null;
                    if (sourceDraft == draft) ShowAttachment(draft);
                }
                writing = false;
                btnInsertPage.Enabled = btnInsertMeaning.Enabled = btnInsertSentence.Enabled = insertImage.Enabled = btnSetting.Enabled = true;
            }
        }

        private void tbxTag_Leave(object sender, EventArgs e)
        {
            try
            {
                File.WriteAllText(tagFileName, tbxTag.Text);
                tag = tbxTag.Text;
                setSuffix();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error: {ex.Message}");
            }
        }

        private void setSuffix()
        {
            suffix = string.IsNullOrWhiteSpace(tbxTag.Text) ? "" : $"[{tbxTag.Text.Trim()}]";
        }
        private string ConvertToNotionFormat(string input, bool copy = true)
        {
            List<string> sentences = input.Split("\r\n".ToCharArray()).ToList();
            List<string> resultSentences = new List<string>();
            foreach (string sentence in sentences)
            {
                if (!String.IsNullOrWhiteSpace(sentence) && !Regex.IsMatch(sentence, @"^\s*(\d+\s*$|\d+:\d+:\d+.*-->)") && sentence[0] != '=')
                {
                    string newSentence;
                    newSentence = sentence.Replace("<i>", "");
                    newSentence = newSentence.Replace("</i>", "");
                    resultSentences.Add(newSentence);
                }
            }
            if (resultSentences.Count == 0) return selectedSentence = "";
            string result = string.Join(" ", resultSentences);
            selectedSentence = result;
            result += suffix;

            if (copy) Clipboard.SetText(result);
            return result;
        }

        private void rtbxSearchResult_MouseUp(object sender, MouseEventArgs e)
        {
            if (rtbxSearchResult.SelectionLength > 0)
            {
                int highlightStart = rtbxSearchResult.SelectionStart;
                int highlightLength = rtbxSearchResult.SelectionLength;
                if (searchResultPreviousHighlightStart != 0 && searchResultPreviousHighlightLength != 0)
                {
                    rtbxSearchResult.SelectionStart = searchResultPreviousHighlightStart;
                    rtbxSearchResult.SelectionLength = searchResultPreviousHighlightLength;
                    rtbxSearchResult.SelectionBackColor = Color.White;
                }
                searchResultPreviousHighlightStart = highlightStart;
                searchResultPreviousHighlightLength = highlightLength;
                rtbxSearchResult.SelectionStart = searchResultPreviousHighlightStart;
                rtbxSearchResult.SelectionLength = searchResultPreviousHighlightLength;
                rtbxSearchResult.SelectionBackColor = Color.Yellow;
                //ConvertSearchResultToNotionFormat(rtbxSearchResult.SelectedText);
            }
        }

        private async void lbxNotionWords_SelectedIndexChanged(object sender, EventArgs e)
        {
            FollowRelations();
            var request = ++pageVersion;
            loadedPage = null;
            SetPageMedia(Array.Empty<MediaAsset>());
            ClearNotes();
            lbxNotionBlocks.Enabled = false;
            notionBlockLoadingPic.Hide();
            if (lbxNotionWords.SelectedItem is not NotionClient.PageChoice choice) return;
            var page = choice.Id;
            notionBlockLoadingPic.Show();
            try
            {
                await ReloadNotes(page, request, null, null);
            }
            catch (Exception ex)
            {
                if (request == pageVersion) MessageBox.Show("Notion: " + ex.Message);
            }
            finally
            {
                if (request == pageVersion) notionBlockLoadingPic.Hide();
            }
        }

        private async Task ReloadNotes(string page, int request, string? inserted, string? after)
        {
            var media = new List<MediaAsset>();
            var data = new List<NoteBlock>();
            await notionClient.FetchPageById(page, media, raw: data);
            if (request != pageVersion || IsDisposed) return;
            if (after != null && inserted == null)
            {
                int anchor = data.FindIndex(b => b.Id == after);
                if (anchor >= 0 && anchor + 1 < data.Count &&
                    !rawNotes.Any(b => b.Id == data[anchor+1].Id)) inserted = data[anchor+1].Id;
            }
            SetPageMedia(media, inserted);
            rawNotes = data;
            senses = NoteSense.Parse(data, (lbxNotionWords.SelectedItem as NotionClient.PageChoice)?.Name ?? "");
            expanded.IntersectWith(senses.Select(s => s.Id));
            loadedPage = page;
            lbxNotionBlocks.Enabled = data.Count > 0;
            highlighted = inserted;
            var added = senses.FirstOrDefault(s => s.Blocks.Any(b => b.Id == inserted));
            if (added != null) expanded.Add(added.Id);
            RenderRows(added?.Id, inserted);
            if (added == null) LocatePart();
        }

        private void btnSelect_Click(object sender, EventArgs e)
        {
            if (rtbxSubtitles.SelectionLength > 0)
            {
                int selectionStart = rtbxSubtitles.SelectionStart;
                int selectionEnd = selectionStart + rtbxSubtitles.SelectionLength - 1;
                int lineStartIndex = rtbxSubtitles.GetFirstCharIndexFromLine(
                    rtbxSubtitles.GetLineFromCharIndex(selectionStart));
                int nextLine = rtbxSubtitles.GetFirstCharIndexFromLine(
                    rtbxSubtitles.GetLineFromCharIndex(selectionEnd) + 1);
                if (nextLine < 0) nextLine = rtbxSubtitles.TextLength;
                rtbxSubtitles.Select(lineStartIndex, nextLine - lineStartIndex);
                int highlightLength = rtbxSubtitles.SelectionLength;
                if (subtitlesPreviousHighlightLength > 0)
                {
                    rtbxSubtitles.SelectionStart = subtitlesPreviousHighlightStart;
                    rtbxSubtitles.SelectionLength = subtitlesPreviousHighlightLength;
                    rtbxSubtitles.SelectionBackColor = Color.White;
                }
                subtitlesPreviousHighlightStart = lineStartIndex;
                subtitlesPreviousHighlightLength = highlightLength;
                rtbxSubtitles.SelectionStart = subtitlesPreviousHighlightStart;
                rtbxSubtitles.SelectionLength = subtitlesPreviousHighlightLength;
                rtbxSubtitles.SelectionBackColor = Color.Yellow;
                subtitleExample = ConvertToNotionFormat(rtbxSubtitles.SelectedText);
                rtbxSubtitles.SelectionLength = 0;
            }
        }

        private void btnFetch_Click(object sender, EventArgs e)
        {
            if (rtbxSubtitles.SelectionLength > 0)
            {
                tbxWord.Text = rtbxSubtitles.SelectedText;
                tbxWord.Text = tbxWord.Text.Replace("\n", " ");
                tbxWord.Text = tbxWord.Text.Trim();
                btnSearch_Click(btnSearch, EventArgs.Empty);
                rtbxSubtitles.SelectionLength = 0;
            }
        }

        private void cbxPartOfSpeech_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (cbxPartOfSpeech.SelectedItem is not string pos ||
                !contentCategorizedByPartOfSpeech.TryGetValue(pos, out var senses)) return;
            meaningDictionary = senses.Select((item, i) => (item, i)).ToDictionary(x => x.i, x => x.item);
            lbxMeaning.DisplayMember = "Value";
            lbxMeaning.ValueMember = "Key";
            lbxMeaning.DataSource = new BindingSource(meaningDictionary, null);
        }

        private void LoadingPictureToggleSetting(PictureBox pictureBox, ListBox listBox, pictureBoxToggle toggle)
        {
            pictureBoxOffCounters.TryAdd(pictureBox, 0);
            if (toggle == pictureBoxToggle.On)
            {
                pictureBoxOffCounters[pictureBox] += 1;
                pictureBox.Show();
                listBox.Enabled = false;
            }
            else
            {
                pictureBoxOffCounters[pictureBox] -= 1;
                if (pictureBoxOffCounters[pictureBox] == 0)
                {
                    pictureBox.Hide();
                    listBox.Enabled = true;
                }
            }
        }

        private void btnFindInSubtitles_Click(object sender, EventArgs e)
        {
            TimeSpan time = new TimeSpan();
            if (TimeSpan.TryParse(tbxFindInSubtitles.Text, out time))
            {
                for (int i = 0; i < 10; i++)
                {
                    time = time - new TimeSpan(0, 0, i);
                    string resultTimeString = time.ToString(@"hh\:mm\:ss");

                    if (rtbxSubtitles.Find(resultTimeString) != -1)
                    {
                        tbxFindInSubtitles.Text = resultTimeString;
                        break;
                    }
                }
            }
            // find the word after the current selection
            int index = rtbxSubtitles.Find(tbxFindInSubtitles.Text, rtbxSubtitles.SelectionStart + rtbxSubtitles.SelectionLength, RichTextBoxFinds.None); // Search for the word
            index = index == -1 ? rtbxSubtitles.Find(tbxFindInSubtitles.Text, 0, RichTextBoxFinds.None) : index;
            if (index != -1) // Check if the word was found
            {
                rtbxSubtitles.SelectionStart = index; // Set the start of the selection to the found index
                rtbxSubtitles.SelectionLength = tbxFindInSubtitles.Text.Length; // Highlight the word
                rtbxSubtitles.SelectionBackColor = Color.Yellow; // Highlight the word with yellow
                rtbxSubtitles.ScrollToCaret(); // Scroll to the selected text
            }
            else
            {
                MessageBox.Show($"The word '{tbxFindInSubtitles.Text}' was not found.", "Search Result");
            }
        }

        private void tbxWord_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;

                btnSearch_Click(btnSearch, EventArgs.Empty);
            }
        }

        private void btnSwitch_Click(object sender, EventArgs e)
        {
            // Assuming panelToToggle is the panel you want to show/hide
            pnlSubtitles.Visible = !pnlSubtitles.Visible;

            // Adjust the form's height based on the panel's visibility
            if (pnlSubtitles.Visible)
            {
                // Expand the form to its original size when the panel is shown
                this.Width += pnlSubtitles.Width;
                btnSwitch.Text = ">";
                setSuffix();
                tag = tbxTag.Text;
                savedSubtitles = rtbxSubtitles.Text;
                subtitleExample = tempExample;
            }
            else
            {
                // Shrink the form when the panel is hidden
                this.Width -= pnlSubtitles.Width;
                btnSwitch.Text = "<";
                suffix = string.Empty;
                tag = string.Empty;
                savedSubtitles = string.Empty;
                tempExample = subtitleExample;
                subtitleExample = string.Empty;
            }
        }

        private void lbxMeaning_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (lbxMeaning.SelectedValue is int key && meaningDictionary.TryGetValue(key, out var selectedMeaning))
            {
                SetSounds(mwVariants, mwPlay, selectedMeaning.Pronunciations);
                ShowAttachment(selectedMeaning);
                if (locate.Checked && !manual.Checked) lbxNotionBlocks.ClearSelected();
                LocatePart();
                rtbxSearchResult.Text = selectedMeaning.ToString();
                rtbxSearchResult.Modified = false;
            }
        }

        private void lbxMeaning_MeasureItem(object sender, MeasureItemEventArgs e)
        {
            if (e.Index >= 0)
            {
                var item = lbxMeaning.Items[e.Index];
                PropertyInfo? propInfo = item.GetType().GetProperty(lbxMeaning.DisplayMember);
                string text = propInfo?.GetValue(item, null)?.ToString() ?? string.Empty;
                SizeF size = e.Graphics.MeasureString(text, lbxMeaning.Font, lbxMeaning.Width);
                e.ItemHeight = (int)size.Height;
            }
        }

        private void lbxMeaning_DrawItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index >= 0)
            {
                var item = lbxMeaning.Items[e.Index];
                PropertyInfo? propInfo = item.GetType().GetProperty(lbxMeaning.DisplayMember);
                string text = propInfo?.GetValue(item, null)?.ToString() ?? string.Empty;
                e.DrawBackground();
                e.DrawFocusRectangle();
                using var brush = new SolidBrush(e.ForeColor);
            e.Graphics.DrawString(text, e.Font ?? Font, brush, e.Bounds);
            }
        }

        private void rtbxSearchResult_Leave(object sender, EventArgs e)
        {
            if (!rtbxSearchResult.Modified || lbxMeaning.SelectedValue is not int key ||
                !meaningDictionary.TryGetValue(key, out var item)) return;

            // Preserve metadata and translation instead of folding the entire header into the definition.
            var lines = rtbxSearchResult.Lines;
            int end = Array.IndexOf(lines, "## Collocation");
            int contextStart = Array.IndexOf(lines, "## Context");
            if (contextStart >= 0 && contextStart < end)
            {
                item.Context = string.Join(Environment.NewLine, lines[(contextStart + 1)..end]).Trim();
                end = contextStart;
            }
            if (item.SourceTag != null && item.Translation.Length > 0 && end > 3)
                item.Translation = lines[end - 1].Trim();
            int start = 2 + (string.IsNullOrEmpty(item.Pronunciation) ? 0 : 1)
                + (string.IsNullOrEmpty(item.UsAudioUrl) ? 0 : 1);
            end -= (string.IsNullOrEmpty(item.PictureURL) ? 0 : 1)
                + (string.IsNullOrEmpty(item.Translation) ? 0 : 1);
            if (end > start) item.Meaning = string.Join(Environment.NewLine, lines[start..end]).Trim();
            int examples = Array.IndexOf(lines, "## example sentences");
            int last = Array.LastIndexOf(lines, "---");
            if (examples >= 0 && last > examples)
                item.Examples = lines[(examples + 1)..last].Select(line => line.TrimStart('-').Trim())
                    .Where(line => line.Length > 0).Distinct().ToList();
            rtbxSearchResult.Modified = false;
        }

        private void tbxFindInSubtitles_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                btnFindInSubtitles_Click(btnFindInSubtitles, EventArgs.Empty);
            }
        }

        private void btnSetting_Click(object sender, EventArgs e)
        {
            //Open another window to set the settings
            SettingForm settingForm = new SettingForm();
            if (settingForm.ShowDialog() != DialogResult.OK) return;
            version++;
            pageVersion++;
            queriedWord = "";
            loadedPage = null;
            SetPageMedia(Array.Empty<MediaAsset>());
            lbxNotionWords.DataSource = null;
            ClearNotes();
            relations?.Close();
            ShowDictionarySetting(); notionClient = new NotionClient();
        }
    }
}



