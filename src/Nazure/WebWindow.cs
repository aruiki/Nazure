using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Nazure;

/// <summary>
/// A window whose inside is a web page (ui/*.html, built into the program), shown by WebView2 over
/// the Windows 11 "Mica" backdrop, light or dark like Windows. Page and window talk by messages:
/// the page calls nazure.send({type, ...}); the window answers with Send(...).
/// </summary>
internal abstract class WebWindow : Form
{
    private const string Origin = "https://nazure.ui/";
    protected readonly WebView2 Web = new();
    private readonly string _page;
    private readonly List<string> _pending = new();
    private bool _ready;

    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    protected WebWindow(string page, string title, Size size)
    {
        _page = page;
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = title;
        Icon = AppIcon.Window;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = size;
        BackColor = Dark ? Color.FromArgb(32, 32, 32) : Color.FromArgb(243, 243, 243);
        Web.Dock = DockStyle.Fill;
        Web.DefaultBackgroundColor = Color.Transparent;
        Controls.Add(Web);
        Load += async (_, _) => await StartAsync();
    }

    /// <summary>Windows is set to dark mode for apps.</summary>
    public static bool Dark
    {
        get
        {
            try
            {
                using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                return k?.GetValue("AppsUseLightTheme") is int v && v == 0;
            }
            catch
            {
                return false;
            }
        }
    }

    /// <summary>The accent colour chosen in Windows, as #rrggbb (Windows blue if unknown).</summary>
    public static string Accent
    {
        get
        {
            try
            {
                using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM");
                if (k?.GetValue("AccentColor") is int abgr)
                    return $"#{abgr & 0xFF:x2}{(abgr >> 8) & 0xFF:x2}{(abgr >> 16) & 0xFF:x2}";
            }
            catch
            {
                // fall through
            }
            return "#005fb8";
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int dark = Dark ? 1 : 0;
        DwmSetWindowAttribute(Handle, 20, ref dark, 4); // dark title bar
        int mica = 2;
        if (DwmSetWindowAttribute(Handle, 38, ref mica, 4) == 0) // Mica backdrop (Windows 11)
        {
            var m = new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            DwmExtendFrameIntoClientArea(Handle, ref m);
            BackColor = Color.Black; // black is see-through where the frame is extended
            Mica = true;
        }
    }

    /// <summary>The Mica backdrop is on (the page should leave its background clear).</summary>
    protected bool Mica { get; private set; }

    private async Task StartAsync()
    {
        try
        {
            var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(AppConfig.Home, "WebView2"));
            await Web.EnsureCoreWebView2Async(env);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "画面を表示する部品（Microsoft Edge WebView2）が見つかりませんでした。\n"
                + "Windows Update を行うか、Microsoft のサイトから「WebView2 ランタイム」を入れてください。\n\n" + ex.Message,
                "Nazure", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            Close();
            return;
        }
        var core = Web.CoreWebView2;
        bool dev = Environment.GetEnvironmentVariable("NAZURE_DEVTOOLS") == "1";
        core.Settings.AreDevToolsEnabled = dev;
        core.Settings.AreDefaultContextMenusEnabled = dev;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.Settings.AreBrowserAcceleratorKeysEnabled = dev;
        core.Settings.IsPasswordAutosaveEnabled = false;
        core.Settings.IsGeneralAutofillEnabled = false;
        core.AddWebResourceRequestedFilter(Origin + "*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += (_, e) => Serve(core, e);
        core.WebMessageReceived += (_, e) =>
        {
            try
            {
                using var doc = JsonDocument.Parse(e.WebMessageAsJson);
                var msg = doc.RootElement;
                if (msg.GetProperty("type").GetString() == "ready")
                {
                    _ready = true;
                    OnReady();
                    foreach (var p in _pending) core.PostWebMessageAsJson(p);
                    _pending.Clear();
                }
                else OnMessage(msg);
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
            }
        };
        // links open in the normal browser, never inside the window
        core.NewWindowRequested += (_, e) => { e.Handled = true; OpenOutside(e.Uri); };
        core.NavigationStarting += (_, e) =>
        {
            if (!e.Uri.StartsWith(Origin, StringComparison.OrdinalIgnoreCase)) { e.Cancel = true; OpenOutside(e.Uri); }
        };
        // for development: run a script once the page is up (screenshots of menus and dialogs)
        if (Environment.GetEnvironmentVariable("NAZURE_PREVIEW_JS") is { Length: > 0 } js)
            core.NavigationCompleted += async (_, _) => { await Task.Delay(400); await core.ExecuteScriptAsync(js); };
        core.Navigate(Origin + _page + $"?dark={(Dark ? 1 : 0)}&mica={(Mica ? 1 : 0)}&accent={Uri.EscapeDataString(Accent)}");
    }

    private static void OpenOutside(string uri)
    {
        if (!uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return;
        try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); } catch { /* nothing to open with */ }
    }

    private static void Serve(CoreWebView2 core, CoreWebView2WebResourceRequestedEventArgs e)
    {
        var name = new Uri(e.Request.Uri).AbsolutePath.TrimStart('/');
        var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("ui/" + name);
        if (stream == null)
        {
            e.Response = core.Environment.CreateWebResourceResponse(null, 404, "Not Found", "");
            return;
        }
        string type = Path.GetExtension(name).ToLowerInvariant() switch
        {
            ".html" => "text/html; charset=utf-8",
            ".css" => "text/css; charset=utf-8",
            ".js" => "text/javascript; charset=utf-8",
            ".svg" => "image/svg+xml",
            ".png" => "image/png",
            _ => "application/octet-stream",
        };
        e.Response = core.Environment.CreateWebResourceResponse(stream, 200, "OK", $"Content-Type: {type}\r\nCache-Control: no-store");
    }

    /// <summary>Sends a message to the page (kept until the page has loaded).</summary>
    protected void Send(object message)
    {
        var json = JsonSerializer.Serialize(message, Json);
        if (_ready && Web.CoreWebView2 != null) Web.CoreWebView2.PostWebMessageAsJson(json);
        else _pending.Add(json);
    }

    /// <summary>The page has loaded and is listening.</summary>
    protected virtual void OnReady() { }

    /// <summary>A message from the page.</summary>
    protected abstract void OnMessage(JsonElement msg);

    [StructLayout(LayoutKind.Sequential)]
    private struct Margins { public int Left, Right, Top, Bottom; }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref Margins margins);
}
