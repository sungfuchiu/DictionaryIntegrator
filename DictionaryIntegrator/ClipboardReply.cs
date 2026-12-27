using System.Runtime.InteropServices;
using DictionaryIntegrator.Entity;

namespace DictionaryIntegrator;

public partial class MainForm
{
    private const int ClipboardUpdate = 0x031D;
    [DllImport("user32.dll")]
    private static extern bool AddClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32.dll")]
    private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

    private System.Windows.Forms.Timer? replyTimer;
    private int attempts;

    private void StartReplyListener(string word)
    {
        StopReplyListener();
        if (!AddClipboardFormatListener(Handle))
        {
            Text = "已複製提問，無法啟動監聽。請用 Import AI 匯入答案";
            return;
        }
        replyTimer = new System.Windows.Forms.Timer { Interval = 150 };
        replyTimer.Tick += CheckReply;
        Text = $"等待 {word} 的 AI 回覆  |  複製 JSON 即可預覽  |  Esc 取消監聽";
    }

    private void StopReplyListener()
    {
        if (replyTimer == null) return;
        replyTimer.Dispose();
        replyTimer = null;
        if (IsHandleCreated) RemoveClipboardFormatListener(Handle);
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        StopReplyListener();
        base.OnHandleDestroyed(e);
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg != ClipboardUpdate || replyTimer == null) return;
        // A clipboard owner may still be publishing its formats. Read after the burst.
        attempts = 0;
        replyTimer.Stop();
        replyTimer.Start();
    }

    internal static MeaningEntity? MatchReply(NoteSource source, string id, string text)
    {
        if (text.Length > 32000 || !text.Contains(id, StringComparison.Ordinal)) return null;
        try { return source.Parse(text, id); }
        catch (FormatException) { return null; }
    }

    private void CheckReply(object? sender, EventArgs e)
    {
        var timer = replyTimer;
        if (timer == null || timer != sender || requests.Count == 0) return;
        if (!Enabled) return; // Wait for an existing modal dialog to close.
        timer.Stop();
        string text;
        try
        {
            text = Clipboard.GetText(TextDataFormat.UnicodeText);
        }
        catch (ExternalException)
        {
            if (timer == replyTimer && ++attempts < 5) timer.Start();
            else Text = "剪貼簿暫時無法讀取，請再按一次複製。";
            return;
        }
        if (timer != replyTimer) return;
        if (string.IsNullOrWhiteSpace(text))
        {
            if (++attempts < 5) timer.Start();
            return;
        }
        if (text.Length > 32000)
        {
            if (requests.Any(r => !r.Received && text.Contains(r.Id, StringComparison.Ordinal)))
                Text = "AI 回覆過長，請縮短段落或減少詞彙數後重試。";
            return;
        }
        if (!requests.Any(r => !r.Received && text.Contains(r.Id, StringComparison.Ordinal)))
        {
            if (text.Contains("\"items\"") || (text.Contains("\"word\"") && text.Contains("\"meaning\"")))
                Text = "沒有配對到等待中的提問，按 F7 查看或用 Import AI 手動匯入。";
            return;
        }
        if (requests.Any(r => r.Prompt == text)) return;
        try { AcceptReply(text, false); }
        catch (FormatException ex)
        {
            if (++attempts < 5 && timer == replyTimer) timer.Start();
            else Text = ex.Message;
        }
    }
}
