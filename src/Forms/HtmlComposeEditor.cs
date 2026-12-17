using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MailClient.Services;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using MimeKit;

namespace MailClient.Forms;

/// <summary>
/// 메일 쓰기 창의 HTML 편집기 (서식이 보이는 편집, WebView2 + contenteditable).
/// 편집 동작은 HtmlComposeEditor.js. 본문 HTML 은 <see cref="Html"/> (인라인 그림은 cid: 주소).
/// </summary>
internal sealed partial class HtmlComposeEditor : UserControl
{
    private const string Origin = "https://compose.mailclient.invalid/";
    private const string CidPrefix = Origin + "cid/";
    /// <summary>처음 커서를 둘 위치. <see cref="SetHtml"/> 의 HTML 에 넣으면 그 자리에 커서를 둠</summary>
    public const string CaretMarker = "<span id=\"mc-caret\"></span>";

    private readonly WebView2 _browser = new() { Dock = DockStyle.Fill };
    /// <summary>현재 본문 (cid: 주소, 커서 표시 없음)</summary>
    private string _html = "";
    /// <summary>다음에 불러올 페이지의 본문 (커서 표시 포함)</summary>
    private string _pageBody = "";
    private int _pageSeq;
    private bool _ready;
    private bool _focusWhenReady;
    private bool _initStarted;

    public HtmlComposeEditor()
    {
        Controls.Add(_browser);
        Theme.Bind(_browser, Theme.ApplyTo);
        _browser.HandleCreated += (_, _) => _ = InitializeAsync();
    }

    /// <summary>WebView2 를 쓸 수 없어 편집기를 시작하지 못함 (<see cref="EditorFailed"/> 를 이미 알림)</summary>
    public bool Failed { get; private set; }
    public string? FailureMessage { get; private set; }

    /// <summary>편집기를 시작하지 못함: 창은 HTML 소스 편집으로 대신함</summary>
    public event EventHandler? EditorFailed;
    /// <summary>사용자가 본문을 바꿈</summary>
    public event EventHandler? ContentChanged;
    /// <summary>파일을 본문에 끌어 놓음 (경로)</summary>
    public event Action<string[]>? FilesDropped;

    /// <summary>cid 로 인라인 그림 찾기 (본문의 cid: 그림 표시용)</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Func<string, MimePart?>? ResolveContentId { get; set; }
    /// <summary>붙여넣은 그림을 인라인 첨부로 추가하고 Content-ID 를 돌려줌 (MIME 형식, 데이터)</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Func<string, byte[], string>? AddInlineImage { get; set; }

    /// <summary>현재 본문 HTML (인라인 그림은 cid: 주소)</summary>
    public string Html => _html;

    /// <summary>본문을 바꿈 (<see cref="CaretMarker"/> 가 있으면 그 자리에 커서). 바꾼 것만으로는 <see cref="ContentChanged"/> 가 오지 않음</summary>
    public void SetHtml(string html)
    {
        _html = html.Replace(CaretMarker, "");
        _pageBody = ToLocalUrls(html);
        Navigate();
    }

    /// <summary>편집기에 포커스 (불러오는 중이면 불러온 뒤)</summary>
    public void FocusEditor()
    {
        _browser.Focus();
        if (_ready) _ = _browser.CoreWebView2.ExecuteScriptAsync("mailEditor.focus()");
        else _focusWhenReady = true;
    }

    /// <summary>편집기의 최신 내용을 <see cref="Html"/> 에 반영 (보내기 직전 등)</summary>
    public async Task FlushAsync()
    {
        if (!_ready || _browser.CoreWebView2 is not { } core) return;
        try
        {
            var json = await core.ExecuteScriptAsync("mailEditor.html()");
            if (JsonSerializer.Deserialize<string>(json) is { } html) _html = FromLocalUrls(html);
        }
        catch (Exception ex)
        {
            Log.Error("compose editor flush", ex);
        }
    }

    // ---------- 초기화 ----------

    private async Task InitializeAsync()
    {
        if (_initStarted || Failed) return;
        _initStarted = true;
        try
        {
            await _browser.EnsureCoreWebView2Async(await WebViewSupport.Environment);
        }
        catch (Exception ex)
        {
            if (IsDisposed) return;
            Log.Error("compose editor init", ex);
            Failed = true;
            FailureMessage = ex is WebView2RuntimeNotFoundException ? "서식 편집기를 쓰려면 " + WebViewSupport.RuntimeMissingMessage : ex.Message;
            EditorFailed?.Invoke(this, EventArgs.Empty);
            return;
        }
        if (IsDisposed) return;

        var core = _browser.CoreWebView2!;
        var settings = core.Settings;
        settings.AreDevToolsEnabled = false;
        settings.AreBrowserAcceleratorKeysEnabled = false;   // F5, Ctrl+F, Ctrl+P 등 브라우저 단축키 끔 (편집 키는 그대로)
        settings.IsStatusBarEnabled = false;
        settings.IsGeneralAutofillEnabled = false;
        settings.IsPasswordAutosaveEnabled = false;
        settings.IsSwipeNavigationEnabled = false;
        settings.IsBuiltInErrorPageEnabled = false;
        settings.IsZoomControlEnabled = true;

        core.AddWebResourceRequestedFilter(Origin + "*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += Browser_WebResourceRequested;
        core.NavigationStarting += (_, e) =>
        {
            if (!e.Uri.StartsWith(Origin, StringComparison.OrdinalIgnoreCase)) e.Cancel = true;   // 편집 중인 페이지에서 벗어나지 않음
        };
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.NavigationCompleted += (_, e) =>
        {
            _ready = e.IsSuccess;
            if (_ready && _focusWhenReady)
            {
                _focusWhenReady = false;
                FocusEditor();
            }
        };
        core.WebMessageReceived += Browser_WebMessageReceived;
        core.ContextMenuRequested += (_, e) => WebViewSupport.TrimContextMenu(e.MenuItems, name => !HiddenMenuItems.Contains(name));
        Theme.ApplyTo(_browser);
        WebViewSupport.RouteShortcuts(_browser, ProcessCmdKey);   // Ctrl+Enter(보내기) 등 창의 단축키
        Navigate();
    }

    /// <summary>오른쪽 클릭 메뉴에서 뺄 항목 (페이지 이동·저장 등 편집과 무관한 것)</summary>
    private static readonly HashSet<string> HiddenMenuItems = new(StringComparer.OrdinalIgnoreCase)
    {
        "back", "forward", "reload", "saveAs", "print", "share", "webCapture", "createQrCode", "sendTabToSelf",
        "openLinkInNewWindow", "saveLinkAs", "saveImageAs", "openImageInNewWindow", "inspectElement"
    };

    private void Navigate()
    {
        if (_browser.CoreWebView2 is not { } core) return;
        _ready = false;
        core.Navigate(PageUrl(++_pageSeq));
    }

    private static string PageUrl(int seq) => Origin + "editor/" + seq;

    // ---------- 페이지·그림 제공 ----------

    private void Browser_WebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        if (sender is not CoreWebView2 core) return;
        var uri = e.Request.Uri;
        var env = core.Environment;
        const string csp = "Content-Security-Policy: default-src 'none'; script-src " + Origin + "editor.js; " +
                           "style-src 'unsafe-inline' *; img-src * data: blob:; font-src * data:\r\n";

        if (uri.StartsWith(Origin + "editor/", StringComparison.OrdinalIgnoreCase))
        {
            var page = BuildPage(_pageBody);
            e.Response = env.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(page)), 200, "OK",
                csp + "Content-Type: text/html; charset=utf-8");
        }
        else if (uri.Equals(Origin + "editor.js", StringComparison.OrdinalIgnoreCase))
        {
            e.Response = env.CreateWebResourceResponse(Script(), 200, "OK", "Content-Type: text/javascript; charset=utf-8");
        }
        else if (uri.StartsWith(CidPrefix, StringComparison.OrdinalIgnoreCase) &&
                 ResolveContentId?.Invoke(Uri.UnescapeDataString(uri[CidPrefix.Length..])) is { Content: { } content } part)
        {
            var ms = new MemoryStream();
            content.DecodeTo(ms);
            ms.Position = 0;
            e.Response = env.CreateWebResourceResponse(ms, 200, "OK", "Content-Type: " + part.ContentType.MimeType);
        }
        else
        {
            e.Response = env.CreateWebResourceResponse(null, 404, "Not Found", "");
        }
    }

    // 글자색을 지정해 두지 않으면 다크 테마에서 기본 글자색이 흰색으로 계산돼, 복사·붙여넣기한 내용에 흰 글자색이 들어감
    private static string BuildPage(string body) =>
        "<!DOCTYPE html><html><head><meta charset=\"utf-8\">" +
        "<style>html{color:#000;height:100%;font-family:'Malgun Gothic','Segoe UI',sans-serif;font-size:13px}body{margin:8px;" +
        "min-height:calc(100% - 16px);outline:none;word-wrap:break-word}img{max-width:100%}</style>" +
        "<script src=\"" + Origin + "editor.js\" defer></script>" +
        "</head><body contenteditable=\"true\" spellcheck=\"false\">" + body + "</body></html>";

    private static Stream Script() =>
        Assembly.GetExecutingAssembly().GetManifestResourceStream("HtmlComposeEditor.js")
        ?? throw new InvalidOperationException("HtmlComposeEditor.js resource missing");

    // 본문의 cid: 그림 주소 ↔ 편집기 안의 주소 (https://compose.mailclient.invalid/cid/…)
    [GeneratedRegex("""(?<=(?:=\s*["']?|url\(\s*["']?))cid:""", RegexOptions.IgnoreCase)]
    private static partial Regex CidUrlRegex();

    private static string ToLocalUrls(string html) => CidUrlRegex().Replace(html, CidPrefix);
    private static string FromLocalUrls(string html) => html.Replace(CidPrefix, "cid:", StringComparison.OrdinalIgnoreCase);

    // ---------- 편집기에서 온 메시지 ----------

    private void Browser_WebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (!string.Equals(e.Source, PageUrl(_pageSeq), StringComparison.OrdinalIgnoreCase)) return;   // 이전 페이지에서 온 것
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var root = doc.RootElement;
            switch (root.GetProperty("type").GetString())
            {
                case "html":
                    var html = FromLocalUrls(root.GetProperty("html").GetString() ?? "");
                    if (html == _html) return;
                    _html = html;
                    ContentChanged?.Invoke(this, EventArgs.Empty);
                    break;
                case "image":
                    InsertPastedImage(root.GetProperty("dataUrl").GetString() ?? "");
                    break;
                case "files":
                    var paths = e.AdditionalObjects?.OfType<CoreWebView2File>().Select(f => f.Path).Where(p => !string.IsNullOrEmpty(p)).ToArray();
                    if (paths is { Length: > 0 }) FilesDropped?.Invoke(paths);
                    break;
            }
        }
        catch (Exception ex)
        {
            Log.Error("compose editor message", ex);
        }
    }

    /// <summary>붙여넣은 그림 (data:image/png;base64,…) → 인라인 첨부로 추가하고 그 자리에 넣음</summary>
    private void InsertPastedImage(string dataUrl)
    {
        var m = DataUrlRegex().Match(dataUrl);
        if (!m.Success || AddInlineImage == null || _browser.CoreWebView2 is not { } core) return;
        var cid = AddInlineImage(m.Groups["mime"].Value, Convert.FromBase64String(m.Groups["data"].Value));
        _ = core.ExecuteScriptAsync("mailEditor.insertImage(" + JsonSerializer.Serialize(CidPrefix + cid) + ")");
    }

    [GeneratedRegex(@"\Adata:(?<mime>image/[\w.+-]+);base64,(?<data>[A-Za-z0-9+/=]+)\z")]
    private static partial Regex DataUrlRegex();
}
