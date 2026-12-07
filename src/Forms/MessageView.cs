using System.Diagnostics;
using System.Text;
using MailClient.Services;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using MimeKit;

namespace MailClient.Forms;

/// <summary>메일 헤더 + 첨부파일 + 본문(HTML)을 표시하는 컨트롤 (미리보기 창 / 읽기 창 공용)</summary>
public class MessageView : UserControl, IDpiAware
{
    private readonly TableLayoutPanel _header;
    private readonly Label _subject;
    private readonly Label _from;
    private readonly Label _to;
    private readonly Label _cc;
    private readonly Label _date;
    private readonly FlowLayoutPanel _attachments;
    private readonly List<(Label Caption, Control Value)> _fields = [];
    private readonly WebView2 _browser;
    private MimeMessage? _message;
    private Font? _metricsFont;

    private int S(int logical) => LogicalToDeviceUnits(logical);
    private Padding S(int l, int t, int r, int b) => new(S(l), S(t), S(r), S(b));

    /// <remarks>
    /// 머리글은 [제목 열 | 값 열] 표 레이아웃이며 행 높이는 내용에 맞춰 자동으로 정해집니다.
    /// 값 레이블 높이는 실제 글꼴로 측정합니다 (<see cref="UpdateMetrics"/>). 고정 픽셀 높이는 화면 배율이 크면 줄이 겹침.
    /// </remarks>
    public MessageView()
    {
        _header = new TableLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2,
            BackColor = SystemColors.ControlLightLight, Padding = S(12, 8, 12, 8)
        };
        _header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        _subject = ValueLabel();
        _subject.Margin = S(0, 0, 0, 6);
        AddRow(null, _subject);

        _from = ValueLabel();
        _to = ValueLabel();
        _cc = ValueLabel();
        _date = ValueLabel();
        _attachments = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, Margin = S(0, 2, 0, 0) };

        AddRow("보낸 사람", _from);
        AddRow("받는 사람", _to);
        AddRow("참조", _cc);
        AddRow("날짜", _date);
        AddRow("첨부", _attachments);

        _browser = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.White };
        _browser.HandleCreated += (_, _) => _ = InitializeBrowserAsync();

        var separator = new Label { Dock = DockStyle.Top, Height = 1, BackColor = SystemColors.ControlDark };

        Controls.Add(_browser);
        Controls.Add(separator);
        Controls.Add(_header);

        Clear();
    }

    private static Label ValueLabel() => new()
    {
        Dock = DockStyle.Fill,
        AutoSize = false,
        AutoEllipsis = true,      // 긴 주소는 … 로 표시 (마우스를 올리면 전체 내용 툴팁)
        UseMnemonic = false,
        TextAlign = ContentAlignment.MiddleLeft
    };

    private void AddRow(string? caption, Control value)
    {
        int row = _header.RowCount++;
        _header.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        if (caption == null)
        {
            _header.Controls.Add(value, 0, row);
            _header.SetColumnSpan(value, 2);
            return;
        }
        var cap = new Label
        {
            Text = caption, AutoSize = true, ForeColor = SystemColors.GrayText, UseMnemonic = false,
            Anchor = AnchorStyles.Left, Margin = S(0, 1, 14, 1)
        };
        if (value is not FlowLayoutPanel) value.Margin = S(0, 1, 0, 1);
        _header.Controls.Add(cap, 0, row);
        _header.Controls.Add(value, 1, row);
        _fields.Add((cap, value));
    }

    private void SetRowVisible(Control value, bool visible)
    {
        value.Visible = visible;
        foreach (var (cap, v) in _fields)
            if (v == value) cap.Visible = visible;
    }

    /// <summary>현재 글꼴(화면 배율 반영)로 줄 높이와 제목 글꼴을 다시 계산</summary>
    private void UpdateMetrics()
    {
        if (ReferenceEquals(_metricsFont, Font)) return;
        _metricsFont = Font;
        // 본문 글꼴보다 2pt 큰 굵은 글꼴. 다른 배율 모니터에서는 Font 크기 자체가 배율에 맞춰 조정돼 있으므로
        // 더하지 않고 비율(9pt → 11pt)로 키움
        _subject.Font = new Font(Font.FontFamily, Font.SizeInPoints * 11f / 9f, FontStyle.Bold);
        int LineHeight(Font f) => TextRenderer.MeasureText("가Agy|", f).Height + S(2);
        _subject.Height = LineHeight(_subject.Font);
        foreach (var l in new[] { _from, _to, _cc, _date }) l.Height = LineHeight(Font);
    }

    // ---------- 본문 표시 (WebView2) ----------
    // 본문은 가상 주소(https://message.mailclient.invalid/N)로 불러오고 WebResourceRequested 에서 HTML 을 돌려줍니다.
    // (NavigateToString 은 2MB 제한이 있어 인라인 이미지(data: URI)가 큰 메일은 표시하지 못함)
    // 주소의 N 은 매번 바꿔 같은 내용도 다시 불러오게 합니다. 응답은 항상 가장 마지막 HTML 입니다.

    private const string BodyOrigin = "https://message.mailclient.invalid/";
    private string _html = "";
    private int _navigationSeq;
    private bool _browserFailed;
    private TextBox? _fallback;

    /// <summary>모든 본문 창이 함께 쓰는 WebView2 환경 (사용자 데이터 폴더: 데이터 위치\WebView2)</summary>
    private static Task<CoreWebView2Environment>? s_environment;

    private static Task<CoreWebView2Environment> BrowserEnvironment =>
        s_environment ??= CoreWebView2Environment.CreateAsync(null, Path.Combine(AppPaths.Root, "WebView2"));

    /// <summary>본문(WebView2)을 쓸 수 있으면 true. 초기화 전이거나 WebView2 런타임이 없으면 false</summary>
    internal bool BrowserReady => _browser.CoreWebView2 != null;

    private async Task InitializeBrowserAsync()
    {
        if (_browser.CoreWebView2 != null || _browserFailed) return;
        try
        {
            await _browser.EnsureCoreWebView2Async(await BrowserEnvironment);
        }
        catch (Exception ex)
        {
            if (IsDisposed) return;
            Log.Error("webview2 init", ex);
            ShowFallback(ex is WebView2RuntimeNotFoundException
                ? "메일 본문을 표시하려면 Microsoft Edge WebView2 런타임이 필요합니다.\r\nhttps://go.microsoft.com/fwlink/p/?LinkId=2124703 에서 설치한 뒤 프로그램을 다시 시작하세요."
                : "메일 본문 표시 기능(WebView2)을 시작하지 못했습니다: " + ex.Message);
            return;
        }
        if (IsDisposed) return;

        var core = _browser.CoreWebView2!;
        var settings = core.Settings;
        settings.IsScriptEnabled = false;               // 메일의 스크립트는 실행하지 않음
        settings.AreDevToolsEnabled = false;
        settings.AreBrowserAcceleratorKeysEnabled = false;   // F5, Ctrl+R(새로 고침), Ctrl+F 등은 창의 단축키로 사용
        settings.IsZoomControlEnabled = true;           // Ctrl+휠 확대/축소
        settings.IsStatusBarEnabled = true;             // 링크에 마우스를 올리면 주소 표시
        settings.IsGeneralAutofillEnabled = false;
        settings.IsPasswordAutosaveEnabled = false;
        settings.IsSwipeNavigationEnabled = false;
        settings.IsBuiltInErrorPageEnabled = false;

        core.AddWebResourceRequestedFilter(BodyOrigin + "*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += Browser_WebResourceRequested;
        core.NavigationStarting += Browser_NavigationStarting;
        core.NewWindowRequested += Browser_NewWindowRequested;
        core.ContextMenuRequested += Browser_ContextMenuRequested;
        if (BrowserController() is { } controller) controller.AcceleratorKeyPressed += Browser_AcceleratorKeyPressed;
        else Log.Error("webview2 keys", new InvalidOperationException("CoreWebView2Controller not found"));
        Navigate();
    }

    /// <summary>WebView2 를 쓸 수 없을 때: 본문을 일반 텍스트로 표시</summary>
    private void ShowFallback(string notice)
    {
        _browserFailed = true;
        _fallback = new TextBox
        {
            Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both,
            BackColor = SystemColors.Window, Tag = notice
        };
        Controls.Add(_fallback);
        _fallback.BringToFront();
        _browser.Visible = false;
        Navigate();
    }

    private void SetHtml(string html)
    {
        _html = html;
        Navigate();
    }

    private void Navigate()
    {
        if (_fallback != null)
        {
            var text = _message == null ? "" : HtmlUtil.HtmlToText(_html);
            _fallback.Text = _fallback.Tag + "\r\n\r\n" + text;
            return;
        }
        _browser.CoreWebView2?.Navigate(BodyOrigin + (++_navigationSeq));
    }

    private void Browser_WebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        if (sender is not CoreWebView2 core) return;
        var path = new Uri(e.Request.Uri).AbsolutePath.Trim('/');
        if (!int.TryParse(path, out _))
        {
            e.Response = core.Environment.CreateWebResourceResponse(null, 404, "Not Found", "");
            return;
        }
        var stream = new MemoryStream(Encoding.UTF8.GetBytes(_html));
        e.Response = core.Environment.CreateWebResourceResponse(stream, 200, "OK", "Content-Type: text/html; charset=utf-8");
    }

    /// <summary>본문 안의 링크: 웹 주소와 mailto: 는 기본 프로그램으로 열고, 본문 창 자체는 이동하지 않음</summary>
    private void Browser_NavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (e.Uri.StartsWith(BodyOrigin, StringComparison.OrdinalIgnoreCase) ||
            e.Uri.StartsWith("about:", StringComparison.OrdinalIgnoreCase)) return;
        e.Cancel = true;
        if (e.IsUserInitiated) OpenExternal(e.Uri);   // 메일이 스스로 이동하는 경우(meta refresh 등)는 열지 않음
    }

    private void Browser_NewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        e.Handled = true;   // 새 WebView2 창은 만들지 않음
        if (e.IsUserInitiated) OpenExternal(e.Uri);
    }

    private static void OpenExternal(string url)
    {
        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) &&
            !url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)) return;
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Error("open link", ex); }
    }

    /// <summary>오른쪽 클릭 메뉴: 복사·전체 선택·인쇄 등 본문에 맞는 항목만 남김 (뒤로, 새로 고침 등 제거)</summary>
    private static readonly HashSet<string> ContextMenuItems = new(StringComparer.OrdinalIgnoreCase)
    {
        "copy", "selectAll", "print", "copyLinkLocation", "copyImage", "copyImageLocation", "saveImageAs", "openLinkInNewWindow"
    };

    private void Browser_ContextMenuRequested(object? sender, CoreWebView2ContextMenuRequestedEventArgs e)
    {
        var items = e.MenuItems;
        for (int i = items.Count - 1; i >= 0; i--)
            if (items[i].Kind != CoreWebView2ContextMenuItemKind.Separator && !ContextMenuItems.Contains(items[i].Name))
                items.RemoveAt(i);
        // 앞뒤와 연속된 구분선 정리
        for (int i = items.Count - 1; i >= 0; i--)
        {
            bool sep = items[i].Kind == CoreWebView2ContextMenuItemKind.Separator;
            if (sep && (i == 0 || i == items.Count - 1 || items[i - 1].Kind == CoreWebView2ContextMenuItemKind.Separator))
                items.RemoveAt(i);
        }
    }

    // ---------- 단축키 ----------

    /// <summary>WinForms WebView2 컨트롤이 내부에 둔 CoreWebView2Controller (공개 속성이 없어 리플렉션으로 찾음)</summary>
    private CoreWebView2Controller? BrowserController() =>
        typeof(WebView2).GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            .Where(f => f.FieldType == typeof(CoreWebView2Controller))
            .Select(f => f.GetValue(_browser) as CoreWebView2Controller)
            .FirstOrDefault(c => c != null);

    /// <summary>
    /// 본문(WebView2)에 포커스가 있을 때 누른 단축키를 창의 단축키 처리(ProcessCmdKey: 메뉴 단축키, 창의 Ctrl+D 등)로 넘깁니다.
    /// WebView2 는 별도 프로세스에서 키를 받으므로 그대로는 창까지 오지 않습니다.
    /// 넘기는 키: Ctrl/Alt 조합, Esc, F1~F24. 화살표·PgUp/PgDn·Delete 등은 본문이 그대로 처리 (스크롤, 선택)
    /// </summary>
    private void Browser_AcceleratorKeyPressed(object? sender, CoreWebView2AcceleratorKeyPressedEventArgs e)
    {
        if (e.KeyEventKind is not (CoreWebView2KeyEventKind.KeyDown or CoreWebView2KeyEventKind.SystemKeyDown)) return;
        var key = (Keys)e.VirtualKey;
        if (key is Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LControlKey or Keys.RControlKey
            or Keys.LShiftKey or Keys.RShiftKey or Keys.LMenu or Keys.RMenu or Keys.LWin or Keys.RWin) return;
        var modifiers = ModifierKeys;
        bool shortcut = (modifiers & (Keys.Control | Keys.Alt)) != 0 || key == Keys.Escape || key is >= Keys.F1 and <= Keys.F24;
        if (!shortcut) return;

        const int WM_KEYDOWN = 0x0100, WM_SYSKEYDOWN = 0x0104;
        var msg = System.Windows.Forms.Message.Create(_browser.Handle, e.KeyEventKind == CoreWebView2KeyEventKind.SystemKeyDown ? WM_SYSKEYDOWN : WM_KEYDOWN,
            (nint)e.VirtualKey, (nint)e.KeyEventLParam);
        if (ProcessCmdKey(ref msg, key | modifiers)) e.Handled = true;
    }

    // ---------- 화면 배율 ----------

    /// <summary>화면 배율이 바뀐 뒤: 머리글 줄 높이·제목 글꼴을 새 글꼴로 다시 계산 (본문은 WebView2 가 모니터 배율을 직접 반영)</summary>
    public void OnDpiRescaled(int oldDpi, int newDpi)
    {
        if (_message != null)
        {
            _metricsFont = null;
            UpdateMetrics();
        }
    }

    public MimeMessage? Message => _message;

    /// <summary>HTML 메일을 왼쪽 정렬로 표시 (메일 자체의 가운데 배치 무시)</summary>
    [System.ComponentModel.DefaultValue(true)]
    public bool LeftAlignHtml { get; set; } = true;

    /// <summary>표시 중인 메일을 현재 설정으로 다시 그림</summary>
    public void Rerender()
    {
        if (_message != null) SetHtml(HtmlUtil.BuildDisplayHtml(_message, LeftAlignHtml));
    }

    public void Clear()
    {
        _message = null;
        _header.Visible = false;
        SetHtml("<html><body style='font-family:Malgun Gothic;color:#888;margin:20px'></body></html>");
    }

    public void ShowMessage(MimeMessage message)
    {
        _message = message;
        UpdateMetrics();
        _header.SuspendLayout();
        _subject.Text = string.IsNullOrEmpty(message.Subject) ? "(제목 없음)" : message.Subject;
        _from.Text = MailStore.FormatAddresses(message.From);
        _to.Text = MailStore.FormatAddresses(message.To);
        _cc.Text = MailStore.FormatAddresses(message.Cc);
        SetRowVisible(_cc, message.Cc.Count > 0);
        _date.Text = message.Date == DateTimeOffset.MinValue ? "" : message.Date.LocalDateTime.ToString("yyyy-MM-dd (ddd) HH:mm:ss");

        _attachments.SuspendLayout();
        _attachments.Controls.Clear();
        var atts = message.Attachments.ToList();
        foreach (var att in atts)
        {
            var link = new LinkLabel { Text = AttachmentName(att), AutoSize = true, Tag = att, UseMnemonic = false, Margin = S(0, 1, 12, 1) };
            link.LinkClicked += Attachment_Clicked;
            _attachments.Controls.Add(link);
        }
        _attachments.ResumeLayout();
        SetRowVisible(_attachments, atts.Count > 0);

        _header.Visible = true;
        _header.ResumeLayout(true);

        SetHtml(HtmlUtil.BuildDisplayHtml(message, LeftAlignHtml));
    }

    private static string AttachmentName(MimeEntity entity) => entity switch
    {
        MimePart p => p.FileName ?? p.ContentType.Name ?? "attachment",
        MessagePart m => (m.Message?.Subject ?? "message") + ".eml",
        _ => "attachment"
    };

    private void Attachment_Clicked(object? sender, LinkLabelLinkClickedEventArgs e)
    {
        if (sender is not LinkLabel { Tag: MimeEntity entity }) return;
        var name = AttachmentName(entity);
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');

        using var dlg = new SaveFileDialog { FileName = name, Title = "첨부파일 저장" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            using (var stream = File.Create(dlg.FileName))
            {
                if (entity is MessagePart { Message: { } inner }) inner.WriteTo(stream);
                else if (entity is MimePart { Content: { } content }) content.DecodeTo(stream);
            }

            if (MessageBox.Show(this, "저장했습니다. 파일을 여시겠습니까?", "첨부파일", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                Process.Start(new ProcessStartInfo(dlg.FileName) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "저장 실패", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    public void Print()
    {
        if (_browser.CoreWebView2 is { } core) core.ShowPrintUI(CoreWebView2PrintDialogKind.Browser);
    }

}
