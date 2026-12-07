using System.Reflection;
using MailClient.Services;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace MailClient.Forms;

/// <summary>메일 본문 보기(<see cref="MessageView"/>)와 HTML 편집기(<see cref="HtmlComposeEditor"/>)가 함께 쓰는 WebView2 도우미</summary>
internal static class WebViewSupport
{
    private static Task<CoreWebView2Environment>? s_environment;

    /// <summary>모든 WebView2 가 함께 쓰는 환경 (사용자 데이터 폴더: 데이터 위치\WebView2)</summary>
    public static Task<CoreWebView2Environment> Environment =>
        s_environment ??= CoreWebView2Environment.CreateAsync(null, Path.Combine(AppPaths.Root, "WebView2"));

    public const string RuntimeMissingMessage =
        "Microsoft Edge WebView2 런타임이 필요합니다.\r\nhttps://go.microsoft.com/fwlink/p/?LinkId=2124703 에서 설치한 뒤 프로그램을 다시 시작하세요.";

    /// <summary>WinForms WebView2 컨트롤이 내부에 둔 CoreWebView2Controller (공개 속성이 없어 리플렉션으로 찾음)</summary>
    public static CoreWebView2Controller? Controller(WebView2 webView) =>
        typeof(WebView2).GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
            .Where(f => f.FieldType == typeof(CoreWebView2Controller))
            .Select(f => f.GetValue(webView) as CoreWebView2Controller)
            .FirstOrDefault(c => c != null);

    /// <summary>
    /// WebView2 에 포커스가 있을 때 누른 단축키를 창의 단축키 처리(ProcessCmdKey)로 넘기도록 연결합니다.
    /// WebView2 는 별도 프로세스에서 키를 받으므로 그대로는 창의 메뉴 단축키·ProcessCmdKey 까지 오지 않습니다.
    /// 넘기는 키: Ctrl/Alt 조합, Esc, F1~F24. 화살표·PgUp/PgDn·Delete·글자 등은 WebView2 가 그대로 처리.
    /// <paramref name="processCmdKey"/> 가 true 를 돌려주면 WebView2 는 그 키를 처리하지 않습니다.
    /// </summary>
    public static void RouteShortcuts(WebView2 webView, ProcessCmdKeyHandler processCmdKey)
    {
        if (Controller(webView) is not { } controller)
        {
            Log.Error("webview2 keys", new InvalidOperationException("CoreWebView2Controller not found"));
            return;
        }
        controller.AcceleratorKeyPressed += (_, e) =>
        {
            if (e.KeyEventKind is not (CoreWebView2KeyEventKind.KeyDown or CoreWebView2KeyEventKind.SystemKeyDown)) return;
            var key = (Keys)e.VirtualKey;
            if (key is Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LControlKey or Keys.RControlKey
                or Keys.LShiftKey or Keys.RShiftKey or Keys.LMenu or Keys.RMenu or Keys.LWin or Keys.RWin) return;
            var modifiers = Control.ModifierKeys;
            bool shortcut = (modifiers & (Keys.Control | Keys.Alt)) != 0 || key == Keys.Escape || key is >= Keys.F1 and <= Keys.F24;
            if (!shortcut) return;

            const int WM_KEYDOWN = 0x0100, WM_SYSKEYDOWN = 0x0104;
            var msg = Message.Create(webView.Handle, e.KeyEventKind == CoreWebView2KeyEventKind.SystemKeyDown ? WM_SYSKEYDOWN : WM_KEYDOWN,
                (nint)e.VirtualKey, (nint)e.KeyEventLParam);
            if (processCmdKey(ref msg, key | modifiers)) e.Handled = true;
        };
    }

    public delegate bool ProcessCmdKeyHandler(ref Message msg, Keys keyData);

    /// <summary>오른쪽 클릭 메뉴에서 <paramref name="keep"/> 가 false 인 항목을 빼고, 앞뒤·연속된 구분선을 정리</summary>
    public static void TrimContextMenu(IList<CoreWebView2ContextMenuItem> items, Func<string, bool> keep)
    {
        for (int i = items.Count - 1; i >= 0; i--)
            if (items[i].Kind != CoreWebView2ContextMenuItemKind.Separator && !keep(items[i].Name))
                items.RemoveAt(i);
        for (int i = items.Count - 1; i >= 0; i--)
        {
            bool sep = items[i].Kind == CoreWebView2ContextMenuItemKind.Separator;
            if (sep && (i == 0 || i == items.Count - 1 || items[i - 1].Kind == CoreWebView2ContextMenuItemKind.Separator))
                items.RemoveAt(i);
        }
    }
}
