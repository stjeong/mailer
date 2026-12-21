using MailClient.Services;

namespace MailClient.Forms;

/// <summary>저장된 보낸 사람 한 명의 이름·주소 편집 (설정 > 보낸 사람)</summary>
public class SenderEditForm : DpiForm
{
    private readonly TextBox _name = new() { PlaceholderText = "비워 두면 다음에 읽는 메일의 이름을 사용" };
    private readonly TextBox _address = new() { PlaceholderText = "예: boss@company.com" };
    private readonly Func<string, string?> _validateAddress;

    public string SenderName { get; private set; }
    public string Address { get; private set; }

    private int S(int logical) => LogicalToDeviceUnits(logical);
    private Padding S(int l, int t, int r, int b) => new(S(l), S(t), S(r), S(b));

    /// <param name="validateAddress">추가 검사 (예: 중복). 오류 문구, 문제 없으면 null</param>
    public SenderEditForm(string name, string address, Func<string, string?> validateAddress)
    {
        _validateAddress = validateAddress;
        SenderName = name;
        Address = address;

        SuspendLayout();
        Text = "보낸 사람 편집";
        Font = new Font("Malgun Gothic", 9f);
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        var t = new TableLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, Padding = S(16, 14, 16, 12)
        };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        void AddField(string label, TextBox box, int row, int bottom)
        {
            box.Width = S(360);
            box.Margin = S(0, 0, 0, bottom);
            box.Text = row == 0 ? name : address;
            t.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = S(0, 0, 10, bottom) }, 0, row);
            t.Controls.Add(box, 1, row);
        }
        AddField("이름", _name, 0, 8);
        AddField("주소", _address, 1, 16);

        var ok = new Button { Text = "확인", AutoSize = true, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "취소", AutoSize = true, DialogResult = DialogResult.Cancel };
        foreach (var b in new[] { ok, cancel })
        {
            b.MinimumSize = new Size(S(84), S(28));
            b.Margin = S(8, 0, 0, 0);
        }
        var buttons = new FlowLayoutPanel
        {
            AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, Margin = Padding.Empty, WrapContents = false
        };
        buttons.Controls.AddRange([cancel, ok]);
        t.Controls.Add(buttons, 0, 2);
        t.SetColumnSpan(buttons, 2);

        Controls.Add(t);
        AcceptButton = ok;
        CancelButton = cancel;

        ok.Click += (_, _) =>
        {
            if (!TryRead()) DialogResult = DialogResult.None;
        };
        ResumeLayout(true);
    }

    private bool TryRead()
    {
        var address = MailRules.NormalizeAddress(_address.Text);
        var problem = address == null ? "이메일 주소를 올바르게 입력하세요. (예: boss@company.com)" : _validateAddress(address);
        if (problem != null)
        {
            MessageBox.Show(this, problem, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            _address.Focus();
            return false;
        }
        SenderName = _name.Text.Trim();
        Address = address!;
        return true;
    }
}
