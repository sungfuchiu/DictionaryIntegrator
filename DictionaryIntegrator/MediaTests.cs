#if OFFLINE_TEST
using DictionaryIntegrator.Entity;
using DictionaryIntegrator.Notion;

namespace DictionaryIntegrator;
public partial class MainForm
{
    private MainForm(NotionClient client, byte[] png)
    {
        notionClient = client;
        InitializeComponent();
        loadPicture = (_, _, _) => Task.FromResult(png);
    }

    internal static void TestMedia(NotionClient client, List<MediaAsset> assets, MeaningEntity meaning)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var png = new MemoryStream();
                using var bitmap = new Bitmap(40, 25);
                bitmap.Save(png, System.Drawing.Imaging.ImageFormat.Png);
                using var form = new MainForm(client, png.ToArray());
                _ = form.Handle;
                form.TestAiHistory();
                form.SetSounds(form.mwVariants, form.mwPlay, meaning.Pronunciations);
                form.ShowAttachment(meaning);
                form.Attach(bitmap);
                var draft = form.Snapshot(meaning);
                if (draft.AttachedPng == null || form.draftImage.Image?.Width != 40 ||
                    draft.UsAudioUrl != meaning.Pronunciations[0].Url.AbsoluteUri) throw new Exception("snapshot");
                form.includeAudio.Checked = false;
                if (form.Snapshot(meaning).UsAudioUrl.Length != 0) throw new Exception("opt out");
                form.ShowAttachment(new MeaningEntity("other"));
                if (form.draftImage.Image != null) throw new Exception("image leak");
                form.ShowAttachment(meaning);
                if (form.draftImage.Image == null) throw new Exception("draft lost");
                Console.WriteLine("PASS preview, per-sense draft, audio opt out and snapshot");
                form.SetPageMedia(assets);
                void WaitForImage()
                {
                    var start = Environment.TickCount64;
                    while (form.thumb.Image == null && Environment.TickCount64 - start < 3000)
                    {
                        Application.DoEvents();
                        Thread.Sleep(10);
                    }
                    if (form.thumb.Image?.Width != 40) throw new Exception("image failed");
                }
                WaitForImage();
                form.SetPageMedia(assets,"e");
                WaitForImage();
                if (form.counter.Text != "3 / 3") throw new Exception("inserted image focus");
                form.SetPageMedia(assets);
                WaitForImage();
                form.MoveImage(-1);
                WaitForImage();
                if (form.counter.Text != "3 / 3" || form.mwVariants.Items.Count != 2 ||
                    form.noteVariants.Items.Count != 2 || form.lbxNotionWords.Right >= form.gallery.Left)
                    throw new Exception("media controls");
                form.MoveImage(1);
                WaitForImage();
                if (form.counter.Text != "1 / 3") throw new Exception("wrap");
                form.SetPageMedia(Array.Empty<MediaAsset>());
                if (form.thumb.Image != null || form.notePlay.Enabled || !form.mwPlay.Enabled)
                    throw new Exception("reset");
                form.TestSenseControls();
                using var window = new RelationWindow(client);
                _ = window.Handle;
                var tree = window.Controls.OfType<TreeView>().Single();
                _ = tree.Handle;
                window.Follow(new NotionClient.PageChoice("old","old","old"));
                window.Follow(new NotionClient.PageChoice("run","run","run"));
                var started = Environment.TickCount64;
                while ((tree.Nodes.Count == 0 || tree.Nodes[0].Nodes[0].Text != "sport") &&
                       Environment.TickCount64 - started < 3500)
                {
                    Application.DoEvents();
                    Thread.Sleep(10);
                }
                if (tree.Nodes.Count != 3 || tree.Nodes[0].Nodes[0].Text != "sport")
                    throw new Exception("tree did not show selected word: " + tree.Nodes.Count + " " + window.Controls.OfType<Label>().First().Text);
                window.Follow(null);
                if (tree.Nodes.Count > 0) throw new Exception("stale links");
                Console.WriteLine("PASS WinForms follows latest selection, loads category titles and clears stale data");
                Console.WriteLine("PASS WinForms thumbnails, gallery navigation, audio options and reset");
            }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error != null) throw error;
    }
}
#endif
