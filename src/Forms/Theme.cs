using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using MailClient.Services;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace MailClient.Forms;

/// <summary>
/// 화면 색 (밝은 테마 / 다크 테마).
/// <para>
/// 기본 컨트롤과 SystemColors 는 WinForms 의 색 모드(<see cref="Application.SetColorMode"/>)가 바꾸고,
/// 이 프로그램이 직접 정한 색은 여기의 값을 씁니다. 컨트롤 속성에 넣어 두는 색은 <see cref="Bind{T}"/> 로 지정해야
/// 실행 중에 테마를 바꿀 때 함께 바뀝니다 (그릴 때마다 읽는 색과 SystemColors 는 그대로 써도 됨).
/// </para>
/// </summary>
internal static class Theme
{
    public static bool IsDark => Application.IsDarkModeEnabled;

    /// <summary>테마가 바뀐 뒤 (창들의 핸들을 다시 만들기 전)</summary>
    public static event Action? Changed;

    private static Color Pick(int light, int dark) => Color.FromArgb(unchecked((int)0xFF000000) | (IsDark ? dark : light));

    // 리본
    public static Color RibbonBody => Pick(0xFAFAFA, 0x2B2B2B);
    public static Color RibbonHeader => Pick(0xF0F0F0, 0x202020);
    public static Color Accent => Pick(0x005FB8, 0x60BFFF);
    public static Color Border => Pick(0xDADADA, 0x454545);
    public static Color SubtleText => Pick(0x606060, 0xA8A8A8);
    public static Color TabHover => Pick(0xE5E5E5, 0x383838);
    public static Color ButtonHover => Pick(0xE5F1FB, 0x38444E);
    public static Color ButtonHoverBorder => Pick(0xCCE4F7, 0x4A5C6A);
    public static Color ButtonChecked => Pick(0xCCE4F7, 0x2F4A60);
    public static Color ButtonCheckedBorder => Pick(0x99C9EF, 0x45708F);
    public static Color ButtonPressed => Pick(0xBCDAF4, 0x3A5F7D);
    public static Color ButtonPressedBorder => Pick(0x78AEE5, 0x5288B0);

    // 트리·목록
    public static Color UnreadFolder => Pick(0x005AAA, 0x7CC4FF);
    public static Color DropTarget => Pick(0xCCE4F7, 0x2F4A60);
    public static Color JunkText => Pick(0x696969, 0x9A9A9A);
    public static Color GroupBack => Pick(0xE6E6E6, 0x3A3A3A);
    public static Color GroupText => Pick(0x333333, 0xDDDDDD);

    // 대화 상자
    public static Color SectionTitle => Pick(0x0054A6, 0x7CC4FF);
    public static Color SectionLine => Pick(0xC8D6E6, 0x46566A);
    public static Color NoteBack => Pick(0xFFF8E1, 0x3D3520);
    public static Color NoteText => Pick(0x784800, 0xF0CF8A);
    public static Color Success => Pick(0x008000, 0x7BCB7B);
    public static Color Error => Pick(0xB22222, 0xFF8A80);
    public static Color Warning => Pick(0xB06000, 0xF0B060);
    public static Color Link => Pick(0x0000FF, 0x7CC4FF);

    /// <summary>메일 본문·편집기의 바탕 (WebView2 가 어두운 화면에서 쓰는 바탕과 같은 색)</summary>
    public static Color WebBack => Pick(0xFFFFFF, 0x121212);

    /// <summary>색을 지금 지정하고, 테마가 바뀔 때마다 다시 지정 (컨트롤이 없어지면 해제)</summary>
    public static T Bind<T>(T control, Action<T> apply) where T : Control
    {
        void Apply() => apply(control);
        Apply();
        Changed += Apply;
        control.Disposed += (_, _) => Changed -= Apply;
        return control;
    }

    /// <summary>LinkLabel 의 기본 링크 색(파랑)은 어두운 바탕에서 읽기 어려워 테마 색으로 지정</summary>
    public static LinkLabel BindLink(LinkLabel link) => Bind(link, l => l.LinkColor = Link);

    /// <summary>프로그램 시작 시 (첫 창을 만들기 전)</summary>
    public static void Initialize(bool dark) => Application.SetColorMode(dark ? SystemColorMode.Dark : SystemColorMode.Classic);

    /// <summary>실행 중에 테마를 바꿔 열려 있는 모든 창에 적용</summary>
    public static void Set(bool dark)
    {
        if (dark == IsDark) return;
        Initialize(dark);
        Changed?.Invoke();
        foreach (var form in Application.OpenForms.OfType<DpiForm>().ToList())
            if (form.IsHandleCreated) form.ReapplyTheme();
    }

    // ---------- WinForms 색 모드가 처리하지 않는 부분 ----------

    /// <summary>제목 표시줄: 이미 열린 창은 WinForms 가 바꿔 주지 않음</summary>
    public static void ApplyTitleBar(Form form)
    {
        const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        int dark = IsDark ? 1 : 0;
        _ = DwmSetWindowAttribute(form.Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));   // 지원하지 않는 Windows 에서는 무시됨
    }

    /// <summary>다크 모드에서 기본 모양이 읽기 어려운 컨트롤(입력 칸, 사용할 수 없는 단추)을 보정 (여러 번 불러도 됨)</summary>
    public static void StyleNative(Control control)
    {
        if (control is TextBoxBase or ListBox) StyleBorder(control);
        // 읽기 전용 칸은 바탕색을 지정하지 않으면 다크 모드에서 흰색으로 남음
        if (control is TextBoxBase { ReadOnly: true } box && box.BackColor == SystemColors.Control) box.BackColor = SystemColors.Control;
        if (control is Button button)
        {
            button.Paint -= Button_Paint;
            button.Paint += Button_Paint;
        }
    }

    /// <summary>다크 테마에서 얇은 테두리로 바꿔 둔 컨트롤 (밝은 테마로 돌아가면 원래 입체 테두리로)</summary>
    private static readonly ConditionalWeakTable<Control, object> FlatBorders = [];
    private static readonly object FlatMark = new();

    /// <summary>입력 칸·목록 상자: 입체 테두리는 다크 모드에서 굵은 흰색으로 그려지므로 얇은 테두리로</summary>
    private static void StyleBorder(Control control)
    {
        BorderStyle current = control is TextBoxBase t ? t.BorderStyle : ((ListBox)control).BorderStyle;
        if (IsDark && current == BorderStyle.Fixed3D)
        {
            FlatBorders.AddOrUpdate(control, FlatMark);
            Set(BorderStyle.FixedSingle);
        }
        else if (!IsDark && FlatBorders.Remove(control)) Set(BorderStyle.Fixed3D);

        void Set(BorderStyle style)
        {
            if (control is TextBoxBase box) box.BorderStyle = style;
            else ((ListBox)control).BorderStyle = style;
        }
    }

    /// <summary>사용할 수 없는 단추: 다크 모드의 기본 글자색은 바탕과 거의 같아 회색으로 다시 그림</summary>
    private static void Button_Paint(object? sender, PaintEventArgs e)
    {
        if (!IsDark || sender is not Button { Enabled: false } b) return;
        int inset = Math.Max(3, b.LogicalToDeviceUnits(4));
        var rect = Rectangle.Inflate(b.ClientRectangle, -inset, -inset);
        using (var back = new SolidBrush(RibbonBody)) e.Graphics.FillRectangle(back, rect);
        TextRenderer.DrawText(e.Graphics, b.Text, b.Font, b.ClientRectangle, Color.FromArgb(0x80, 0x80, 0x80),
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.HidePrefix);
    }

    /// <summary>상태 표시줄: 시스템 모양은 다크 테마에서도 흰색으로 그려짐</summary>
    public static void BindStatusStrip(StatusStrip strip) =>
        Bind(strip, s => s.RenderMode = IsDark ? ToolStripRenderMode.ManagerRenderMode : ToolStripRenderMode.System);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    // ---------- WebView2 ----------

    /// <summary>
    /// WebView2 화면을 현재 테마로. 어두운 테마에서는 브라우저의 자동 다크 모드로 그립니다: 화면에 그릴 때만 색을 바꾸므로
    /// 본문 HTML, 복사한 내용, 보내는 메일의 색은 원래대로이고 그림도 그대로 보입니다.
    /// </summary>
    public static void ApplyTo(WebView2 webView)
    {
        webView.DefaultBackgroundColor = WebBack;
        if (webView.CoreWebView2 is not { } core) return;
        _ = ApplyAsync(core, IsDark);

        static async Task ApplyAsync(CoreWebView2 core, bool dark)
        {
            try
            {
                core.Profile.PreferredColorScheme = dark ? CoreWebView2PreferredColorScheme.Dark : CoreWebView2PreferredColorScheme.Light;
                await core.CallDevToolsProtocolMethodAsync("Emulation.setAutoDarkModeOverride", dark ? """{"enabled":true}""" : "{}");
            }
            catch (Exception ex)
            {
                Log.Error("webview2 theme", ex);
            }
        }
    }
}
