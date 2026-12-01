using System.Text;

namespace MailClient.Forms;

internal sealed class MailHeadersForm : DpiForm
{
    public MailHeadersForm(byte[] source)
    {
        Text = "메일 헤더 보기";
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        ClientSize = new Size(LogicalToDeviceUnits(700), LogicalToDeviceUnits(460));

        var headers = DecodeSource(source.AsSpan(0, GetHeaderLength(source)));
        var sourceText = new TextBox
        {
            AccessibleName = "메일 헤더",
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            WordWrap = false,
            ScrollBars = ScrollBars.Both,
            Text = headers
        };
        var showFullSource = new CheckBox { Text = "전체 소스 보기", AutoSize = true };
        showFullSource.CheckedChanged += (_, _) =>
        {
            sourceText.AccessibleName = showFullSource.Checked ? "메일 전체 소스" : "메일 헤더";
            sourceText.Text = showFullSource.Checked ? DecodeSource(source) : headers;
            sourceText.Select(0, 0);
            sourceText.ScrollToCaret();
        };
        var close = new Button { Text = "닫기", AutoSize = true, DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            AutoSize = true,
            FlowDirection = FlowDirection.RightToLeft
        };
        buttons.Controls.AddRange([close, showFullSource]);
        Controls.Add(sourceText);
        Controls.Add(buttons);
        CancelButton = close;
        ActiveControl = sourceText;
    }

    private static string DecodeSource(ReadOnlySpan<byte> source) =>
        Encoding.UTF8.GetString(source).ReplaceLineEndings("\r\n").Replace("\0", "\u2400");

    // 첫 빈 줄 전까지 표시해 헤더의 순서와 접힌 줄을 유지합니다.
    private static int GetHeaderLength(ReadOnlySpan<byte> source)
    {
        int lineStart = 0;
        for (int i = 0; i < source.Length; i++)
        {
            if (source[i] != '\n') continue;
            if (i == lineStart || (i == lineStart + 1 && source[lineStart] == '\r'))
                return lineStart;
            lineStart = i + 1;
        }
        return source.Length;
    }
}
