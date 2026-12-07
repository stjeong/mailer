using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace MailClient.Forms;

internal sealed partial class ComposeBodyTextBox : TextBox
{
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Func<IDataObject, bool>? PasteContent { get; set; }

    /// <summary>
    /// HTML 소스 편집 중이면 true: 줄 맨 앞의 "*" + Space 로 글머리 기호 목록(&lt;ul&gt;)을 시작하고,
    /// 목록 항목 안의 Enter 로 다음 항목을 만듦 (빈 항목에서 Enter 는 목록 끝내기)
    /// </summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool HtmlMode { get; set; }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData is (Keys.Control | Keys.V) or (Keys.Shift | Keys.Insert) && TryPasteContent())
            return true;
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void WndProc(ref Message m)
    {
        const int WmPaste = 0x0302;
        if (m.Msg == WmPaste && TryPasteContent()) return;
        base.WndProc(ref m);
    }

    private bool TryPasteContent()
    {
        if (ReadOnly || PasteContent == null) return false;
        try { return Clipboard.GetDataObject() is { } data && PasteContent(data); }
        catch (ExternalException) { return false; }
    }

    // ---------- 글머리 기호 목록 (HTML 소스 편집) ----------

    protected override void OnKeyPress(KeyPressEventArgs e)
    {
        if (HtmlMode && !ReadOnly && SelectionLength == 0 && ModifierKeys == Keys.None)
        {
            if (e.KeyChar == ' ' && StartBulletList()) { e.Handled = true; return; }
            if (e.KeyChar == '\r' && ContinueBulletList()) { e.Handled = true; return; }
        }
        base.OnKeyPress(e);
    }

    private (int Start, int End) CurrentLine()
    {
        var text = Text;
        int caret = SelectionStart;
        int start = caret == 0 ? 0 : text.LastIndexOf('\n', caret - 1) + 1;
        int end = text.IndexOf('\n', caret);
        if (end < 0) end = text.Length;
        else if (end > start && text[end - 1] == '\r') end--;
        return (start, end);
    }

    /// <summary>줄의 첫 글자가 "*" 이고 커서가 그 바로 뒤일 때: 그 줄을 &lt;ul&gt;&lt;li&gt; 목록으로 바꿈 (커서 뒤의 글자는 항목 내용)</summary>
    private bool StartBulletList()
    {
        var (start, end) = CurrentLine();
        int caret = SelectionStart;
        if (caret != start + 1 || Text[start] != '*') return false;

        var rest = Text[caret..end];
        const string open = "<ul>\r\n<li>";
        Replace(start, end - start, open + rest + "</li>\r\n</ul>");
        Select(start + open.Length, 0);
        return true;
    }

    /// <summary>
    /// 범위를 글자로 바꿈. EM_REPLACESEL(되돌리기 가능)을 써서 Ctrl+Z 로 바꾸기 전으로 돌아갈 수 있게 함
    /// (SelectedText 속성은 되돌리기 기록을 지움)
    /// </summary>
    private void Replace(int start, int length, string text)
    {
        const int EM_REPLACESEL = 0x00C2;
        Select(start, length);
        SendMessage(Handle, EM_REPLACESEL, 1, text);
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageW", CharSet = CharSet.Unicode)]
    private static extern nint SendMessage(nint hWnd, int msg, nint wParam, string lParam);

    [GeneratedRegex(@"\A(?<indent>[ \t]*)<li>(?<content>.*)</li>[ \t]*\z", RegexOptions.IgnoreCase)]
    private static partial Regex ListItemLineRegex();

    /// <summary>
    /// "&lt;li&gt;…&lt;/li&gt;" 줄의 항목 내용 안에서 Enter:
    /// 내용이 있으면 커서 위치에서 나눠 다음 항목을 만들고, 빈 항목이면 그 줄을 지우고 &lt;/ul&gt; 다음 줄로 나감
    /// </summary>
    private bool ContinueBulletList()
    {
        var (start, end) = CurrentLine();
        var text = Text;
        var m = ListItemLineRegex().Match(text[start..end]);
        if (!m.Success) return false;
        int contentStart = start + m.Groups["content"].Index;
        int contentEnd = contentStart + m.Groups["content"].Length;
        int caret = SelectionStart;
        if (caret < contentStart || caret > contentEnd) return false;

        if (string.IsNullOrWhiteSpace(m.Groups["content"].Value))
        {
            // 빈 항목: 다음 줄이 </ul> 이면 항목 줄을 지우고 목록 뒤에 새 줄
            int nextStart = text.IndexOf('\n', end);
            if (nextStart < 0) return false;
            nextStart++;
            int nextEnd = text.IndexOf('\n', nextStart);
            if (nextEnd < 0) nextEnd = text.Length;
            else if (text[nextEnd - 1] == '\r') nextEnd--;
            if (!text[nextStart..nextEnd].Trim().Equals("</ul>", StringComparison.OrdinalIgnoreCase)) return false;

            var closing = text[nextStart..nextEnd];
            Replace(start, nextEnd - start, closing + "\r\n");
            Select(start + closing.Length + 2, 0);
            return true;
        }

        var insert = "</li>\r\n" + m.Groups["indent"].Value + "<li>";
        Replace(caret, 0, insert);
        Select(caret + insert.Length, 0);
        return true;
    }
}
