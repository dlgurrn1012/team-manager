using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;
using Microsoft.Web.WebView2.WinForms;

namespace TeamMaker;

static class Program
{
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);

    [STAThread]
    static void Main()
    {
        // 이미 켜져 있으면 그 창을 앞으로 가져오고 끝냄
        using var mutex = new Mutex(true, "TeamMaker.SingleInstance", out bool first);
        if (!first)
        {
            var other = System.Diagnostics.Process.GetProcessesByName(System.Diagnostics.Process.GetCurrentProcess().ProcessName)
                .FirstOrDefault(p => p.Id != Environment.ProcessId && p.MainWindowHandle != IntPtr.Zero);
            if (other != null) { ShowWindow(other.MainWindowHandle, 9); SetForegroundWindow(other.MainWindowHandle); }
            return;
        }
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}

class MainForm : Form
{
    static readonly string AppDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TeamMaker");
    const string Origin = "https://teammaker.app/";
    readonly WebView2 web = new() { Dock = DockStyle.Fill };
    readonly byte[] page;

    public MainForm()
    {
        Text = "팀 관리";
        // 시작할 때는 항상 화면 너비 75%, 높이 90% 크기로 가운데에 열림 (최대화 아님). 크기 조절·최대화는 자유롭게 가능
        var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1600, 900);
        StartPosition = FormStartPosition.Manual;
        Size = new Size((int)(area.Width * 0.75), (int)(area.Height * 0.9));
        Location = new Point(area.X + (area.Width - Width) / 2, area.Y + (area.Height - Height) / 2);
        MinimumSize = new Size(Math.Min(900, area.Width), Math.Min(620, area.Height));
        WindowState = FormWindowState.Normal;
        BackColor = Color.FromArgb(250, 250, 250);
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        web.DefaultBackgroundColor = BackColor;
        Controls.Add(web);

        using (var s = typeof(MainForm).Assembly.GetManifestResourceStream("index.html")!)
        using (var m = new MemoryStream()) { s.CopyTo(m); page = m.ToArray(); }

        Load += async (_, _) => await InitAsync();
    }

    async Task InitAsync()
    {
        try
        {
            var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(AppDir, "webview"));
            await web.EnsureCoreWebView2Async(env);
        }
        catch (Exception)
        {
            MessageBox.Show(this,
                "화면 구성 요소(WebView2 런타임)가 없어 실행할 수 없습니다.\n\nMicrosoft 사이트에서 'WebView2 Runtime'을 설치한 뒤 다시 실행하세요.",
                "팀 관리", MessageBoxButtons.OK, MessageBoxIcon.Error);
            Close();
            return;
        }

        var core = web.CoreWebView2;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.IsStatusBarEnabled = false;

        // 화면 파일을 디스크에 풀지 않고 프로그램 안에서 바로 넘겨줌 (명단 등은 WebView 저장소에 남음)
        core.AddWebResourceRequestedFilter(Origin + "*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += (_, e) =>
        {
            if (!e.Request.Uri.StartsWith(Origin + "index.html")) return;
            e.Response = core.Environment.CreateWebResourceResponse(
                new MemoryStream(page), 200, "OK", "Content-Type: text/html; charset=utf-8");
        };
        core.Navigate(Origin + "index.html");

        // 화면에서 보낸 사진의 글자를 Windows 글자 인식(OCR)으로 읽어서 돌려줌
        core.WebMessageReceived += async (_, e) =>
        {
            string? id = null;
            try
            {
                using var doc = JsonDocument.Parse(e.WebMessageAsJson);
                var root = doc.RootElement;
                var type = root.GetProperty("type").GetString();
                if (type != "ocr" && type != "ocr-clipboard") return;
                id = root.GetProperty("id").GetString();
                var bytes = type == "ocr" ? Convert.FromBase64String(root.GetProperty("data").GetString()!) : ClipboardImage();
                var lines = await ReadText(bytes);
                core.PostWebMessageAsJson(JsonSerializer.Serialize(new { type = "ocr", id, lines }));
            }
            catch (Exception ex)
            {
                core.PostWebMessageAsJson(JsonSerializer.Serialize(new { type = "ocr", id, error = ex.Message }));
            }
        };

        // 창이 좁으면 화면 전체를 살짝 줄여서 3단(명단 | 오늘 참여 | 결과)이 한 줄에 들어오게
        FitZoom();
        Resize += (_, _) => FitZoom();
    }

    const double LayoutWidth = 1120; // 3단이 들어가는 최소 폭 (화면 기준 px)
    const double BaseZoom = 0.85;    // 기본 배율: 한 화면에 명단이 더 많이 보이도록 살짝 줄여서 표시

    // 클립보드에 있는 캡처 이미지(또는 복사한 사진 파일)를 PNG 바이트로
    static byte[] ClipboardImage()
    {
        if (Clipboard.ContainsImage() && Clipboard.GetImage() is Image img)
        {
            using (img)
            using (var ms = new MemoryStream())
            {
                img.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                return ms.ToArray();
            }
        }
        if (Clipboard.ContainsFileDropList())
        {
            var exts = new[] { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp" };
            foreach (string? f in Clipboard.GetFileDropList())
                if (f != null && exts.Contains(Path.GetExtension(f).ToLowerInvariant())) return File.ReadAllBytes(f);
        }
        throw new InvalidOperationException("클립보드에 캡처한 사진이 없습니다. 카톡 참여자 목록을 캡처(Win+Shift+S 등)한 뒤 다시 눌러주세요.");
    }

    static async Task<string[]> ReadText(byte[] image)
    {
        var engine = OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("ko"))
            ?? throw new InvalidOperationException("이 PC에 한국어 글자 인식 기능이 없습니다. Windows 설정 → 언어에서 한국어를 추가해 주세요.");

        using var stream = new InMemoryRandomAccessStream();
        using (var w = new DataWriter(stream.GetOutputStreamAt(0)))
        {
            w.WriteBytes(image);
            await w.StoreAsync();
            await w.FlushAsync();
            w.DetachStream();
        }
        stream.Seek(0);
        var decoder = await BitmapDecoder.CreateAsync(stream);

        // 캡처한 작은 글씨는 키워서 읽어야 잘 인식됨
        uint scale = decoder.PixelWidth < 1000 ? 3u : decoder.PixelWidth < 2000 ? 2u : 1u;
        uint maxSide = (uint)OcrEngine.MaxImageDimension;
        while (scale > 1 && Math.Max(decoder.PixelWidth, decoder.PixelHeight) * scale > maxSide) scale--;
        var transform = new BitmapTransform
        {
            ScaledWidth = decoder.PixelWidth * scale,
            ScaledHeight = decoder.PixelHeight * scale,
            InterpolationMode = BitmapInterpolationMode.Fant,
        };
        using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
            transform, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage);
        var result = await engine.RecognizeAsync(bitmap);
        return result.Lines.Select(l => l.Text).ToArray();
    }

    void FitZoom()
    {
        if (web.CoreWebView2 == null || WindowState == FormWindowState.Minimized) return;
        double dip = ClientSize.Width * 96.0 / DeviceDpi;
        web.ZoomFactor = Math.Clamp(dip / LayoutWidth, 0.6, BaseZoom);
    }
}
