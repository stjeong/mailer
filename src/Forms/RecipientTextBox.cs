namespace MailClient.Forms;

/// <summary>
/// 받는 사람·참조·숨은 참조 입력란. 수신자를 마우스로 누르면 그 수신자 전체("이름" &lt;주소&gt;)를 선택합니다.
/// <para>이미 선택된 수신자를 다시 누르면 그 자리에 커서를 놓아 일부만 고칠 수 있습니다.
/// 끌어서 선택, Shift+클릭, 두 번 클릭(단어 선택)은 원래대로 동작합니다.</para>
/// </summary>
public sealed class RecipientTextBox : TextBox
{
    private const int WM_LBUTTONDOWN = 0x0201;

    private bool _clickPending;                      // 왼쪽 버튼 한 번 누름 (떼면 선택)
    private (int Start, int Length)? _selectedBefore;   // 누르기 직전의 선택 (포커스가 있었을 때만)

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_LBUTTONDOWN)
        {
            // 기본 처리가 선택을 풀기 전에 기억
            _selectedBefore = Focused && SelectionLength > 0 ? (SelectionStart, SelectionLength) : null;
        }
        base.WndProc(ref m);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        _clickPending = e.Button == MouseButtons.Left && e.Clicks == 1 && ModifierKeys == Keys.None;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left || !_clickPending) return;
        _clickPending = false;
        if (SelectionLength > 0) return;   // 끌어서 선택함
        if (SelectionStart >= TextLength) return;   // 글자 뒤 빈 곳: 이어서 입력할 수 있게 커서만
        if (RecipientAt(Text, SelectionStart) is { } range && range != _selectedBefore)
            Select(range.Start, range.Length);
    }

    /// <summary>
    /// 그 위치에 있는 수신자의 범위 (앞뒤 공백과 구분 문자 ';' ',' 제외). 빈 칸이면 null.
    /// 따옴표로 묶은 이름 안의 구분 문자는 이름의 일부로 봅니다.
    /// </summary>
    internal static (int Start, int Length)? RecipientAt(string text, int position)
    {
        int start = 0, end = text.Length;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '"' && ClosingQuote(text, i) is var close and > 0) { i = close; continue; }
            if (text[i] is not (';' or ',')) continue;
            if (i >= position) { end = i; break; }
            start = i + 1;
        }
        while (start < end && char.IsWhiteSpace(text[start])) start++;
        while (end > start && char.IsWhiteSpace(text[end - 1])) end--;
        return end > start ? (start, end - start) : null;
    }

    /// <summary>여는 따옴표의 짝 (\" 는 건너뜀). 닫지 않았으면 -1</summary>
    private static int ClosingQuote(string text, int open)
    {
        for (int i = open + 1; i < text.Length; i++)
        {
            if (text[i] == '\\') i++;
            else if (text[i] == '"') return i;
        }
        return -1;
    }
}
