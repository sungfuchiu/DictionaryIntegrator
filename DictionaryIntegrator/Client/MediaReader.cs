using DictionaryIntegrator.Entity;
using DictionaryIntegrator.Notion;
using System.Runtime.InteropServices;

namespace DictionaryIntegrator.Client;

internal static class MediaReader
{
    // Separate client: never send the Notion bearer token to a media host.
    private static readonly HttpClient Http = new(new HttpClientHandler
    {
        UseCookies = false, AllowAutoRedirect = false
    }) { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 12 * 1024 * 1024 };

    public static async Task<byte[]> Read(MediaAsset asset, NotionClient notes, CancellationToken token)
    {
        if (asset.FileBlock is string id && asset.Expiry <= DateTimeOffset.UtcNow.AddMinutes(1))
            asset = await notes.RefreshMedia(id);
        for (int attempt = 0; ; attempt++)
        {
            using var response = await Http.GetAsync(asset.Url, token);
            if (attempt == 0 && asset.FileBlock is string block && (int)response.StatusCode is 401 or 403)
            {
                asset = await notes.RefreshMedia(block);
                continue;
            }
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsByteArrayAsync(token);
        }
    }

    internal static string Reason(Exception error) => error switch
    {
        HttpRequestException { StatusCode: { } code } => $"HTTP {(int)code} " + ((int)code switch
        {
            401 or 403 => "拒絕存取", 404 => "找不到圖片", 429 => "請求過多",
            >= 300 and < 400 => "網址轉址", _ => "下載失敗"
        }),
        OperationCanceledException => "下載逾時",
        InvalidDataException => "圖片尺寸過大",
        ArgumentException or OutOfMemoryException => "格式不支援或檔案損毀",
        _ => "網路或檔案讀取失敗"
    };

    internal static async Task OpenOriginal(MediaAsset item, NotionClient notes)
    {
        try
        {
            if (item.FileBlock is string id && item.Expiry <= DateTimeOffset.UtcNow.AddMinutes(1))
                item = await notes.RefreshMedia(id);
            if (item.Url.Scheme != Uri.UriSchemeHttps || item.Url.IsLoopback || item.Url.UserInfo.Length != 0)
                throw new InvalidOperationException();
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(item.Url.AbsoluteUri)
                { UseShellExecute = true });
        }
        catch { MessageBox.Show("無法開啟原圖，請至 Notion 檢查來源。"); }
    }

    internal static Bitmap Decode(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        using var image = Image.FromStream(stream);
        if ((long)image.Width * image.Height > 32000000) throw new InvalidDataException();
        return new Bitmap(image);
    }
}

// Play one short pronunciation at a time with the Windows multimedia driver.
internal sealed class PronunciationPlayer : IDisposable
{
    [DllImport("winmm.dll", EntryPoint = "mciSendStringW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int Command(string command, IntPtr result, int length, IntPtr callback);

    private string? path;
    private string? alias;
    private readonly System.Windows.Forms.Timer cleanup = new() { Interval = 45000 };

    public PronunciationPlayer() => cleanup.Tick += (_, _) => Stop();

    public void Play(byte[] bytes)
    {
        Stop();
        bool wav = bytes.Length > 12 && bytes.AsSpan(0, 4).SequenceEqual(System.Text.Encoding.ASCII.GetBytes("RIFF"));
        if (bytes.Length < 4 || (!wav && !(bytes[0] == 0xff && (bytes[1] & 224) == 224)
            && !(bytes[0] == 73 && bytes[1] == 68 && bytes[2] == 51)))
            throw new InvalidDataException();
        alias = "ql" + Guid.NewGuid().ToString("N");
        path = Path.Combine(Path.GetTempPath(), alias + (wav ? ".wav" : ".mp3"));
        try
        {
            File.WriteAllBytes(path, bytes);
            var driver = wav ? "waveaudio" : "mpegvideo";
            if (Command($"open \"{path}\" type {driver} alias {alias}", IntPtr.Zero, 0, IntPtr.Zero) != 0 ||
                Command($"play {alias}", IntPtr.Zero, 0, IntPtr.Zero) != 0)
                throw new InvalidOperationException();
            cleanup.Start();
        }
        catch { Stop(); throw; }
    }

    public void Stop()
    {
        cleanup.Stop();
        if (alias != null) Command("close " + alias, IntPtr.Zero, 0, IntPtr.Zero);
        alias = null;
        if (path != null)
        {
            try { File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            path = null;
        }
    }

    public void Dispose() { Stop(); cleanup.Dispose(); }
}
