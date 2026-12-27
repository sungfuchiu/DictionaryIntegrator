using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace DictionaryIntegrator;

public partial class MainForm
{
    private bool openingChat;

    private async void AskChat(bool analysis = false)
    {
        var source = CurrentSource();
        if (analysis) source = source with { Word = "" };
        if (!analysis && source.Word.Length == 0) { MessageBox.Show("請先輸入或選取單字。"); return; }
        openingChat = true;
        try
        {
            var question = CopyQuestion(source, analysis);
            var status = Text;
            var result = await ChatBridge.Paste(question);
            if (!IsDisposed && Text == status) Text = result + "  |  " + status;
        }
        catch (ExternalException) { Text = "剪貼簿暫時無法使用，請重試"; }
        finally { openingChat = false; }
    }
}

internal static class ChatBridge
{
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr hwnd, int command);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();

    internal static bool IsComposer(string classes) => classes.Split(' ').Contains("ProseMirror");
    internal static bool CanPaste(bool focused, string draft, bool foreground, bool unchanged)
        => focused && string.IsNullOrWhiteSpace(draft) && foreground && unchanged;

    private static IntPtr FindWindow()
    {
        var handles = new HashSet<IntPtr>();
        foreach (var p in Process.GetProcessesByName("ChatGPT"))
        {
            using (p)
            {
                if (p.MainWindowHandle != IntPtr.Zero) handles.Add(p.MainWindowHandle);
            }
        }
        return handles.Count == 1 ? handles.Single() : IntPtr.Zero;
    }

    private static bool FocusEmptyEditor(IntPtr hwnd, uint sequence)
    {
        if (GetForegroundWindow() != hwnd) return false;
        var root = AutomationElement.FromHandle(hwnd);
        var edits = root.FindAll(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit));
        var editors = edits.Cast<AutomationElement>().Where(e => !e.Current.IsOffscreen &&
            e.Current.IsEnabled && e.Current.IsKeyboardFocusable && IsComposer(e.Current.ClassName)).ToList();
        if (editors.Count != 1) return false;
        var editor = editors[0];
        var value = (ValuePattern)editor.GetCurrentPattern(ValuePattern.Pattern);
        if (value.Current.IsReadOnly || !string.IsNullOrWhiteSpace(value.Current.Value) || GetForegroundWindow() != hwnd)
            return false;
        if (!editor.Current.HasKeyboardFocus) editor.SetFocus();
        return CanPaste(editor.Current.HasKeyboardFocus, value.Current.Value,
            GetForegroundWindow() == hwnd, GetClipboardSequenceNumber() == sequence);
    }

    internal static async Task<string> Paste(string question)
    {
        const string manual = "提問已複製，請在 ChatGPT 確認草稿後自行貼上";
        try
        {
            var sequence = GetClipboardSequenceNumber();
            var window = FindWindow();
            if (window == IntPtr.Zero) return "請開啟單一 ChatGPT 視窗，提問已複製";
            if (IsIconic(window)) ShowWindowAsync(window, 9);
            SetForegroundWindow(window);
            for (int i = 0; i < 10 && GetForegroundWindow() != window; i++) await Task.Delay(50);
            if (GetForegroundWindow() != window) return manual;
            for (int i = 0; i < 3; i++)
            {
                if (await Task.Run(() => FocusEmptyEditor(window, sequence)))
                {
                    if (Clipboard.GetText() != question || GetClipboardSequenceNumber() != sequence)
                        return "剪貼簿已變更，未貼上，請重按 F2";
                    if (Control.ModifierKeys != Keys.None || GetForegroundWindow() != window) return manual;
                    SendKeys.SendWait("^v");
                    return "已要求貼上，請確認內容後按 Enter";
                }
                await Task.Delay(140);
            }
        }
        catch (Exception ex) when (ex is ExternalException or InvalidOperationException or
            ArgumentException or ElementNotAvailableException or ElementNotEnabledException or
            UnauthorizedAccessException or NotSupportedException or System.ComponentModel.Win32Exception)
        {
            Debug.WriteLine(ex.GetType().Name);
        }
        return manual;
    }
}
