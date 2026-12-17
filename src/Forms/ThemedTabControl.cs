namespace MailClient.Forms;

/// <summary>다크 테마를 지원하는 TabControl (Windows 기본 TabControl 은 다크 테마에서도 탭과 바탕을 흰색으로 그림)</summary>
internal sealed class ThemedTabControl : TabControl
{
    public ThemedTabControl() => Theme.Bind(this, t => t.ApplyTheme());

    private void ApplyTheme()
    {
        // 어두운 테마에서만 직접 그림. 밝은 테마는 기본 모양 그대로
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, Theme.IsDark);
        foreach (TabPage page in TabPages) ApplyTheme(page);
        Invalidate();
    }

    private static void ApplyTheme(TabPage page)
    {
        page.BackColor = Theme.IsDark ? Theme.RibbonBody : Color.Empty;
        page.UseVisualStyleBackColor = !Theme.IsDark;
    }

    protected override void OnControlAdded(ControlEventArgs e)
    {
        base.OnControlAdded(e);
        if (e.Control is TabPage page) ApplyTheme(page);
    }

    protected override void OnSelectedIndexChanged(EventArgs e)
    {
        base.OnSelectedIndexChanged(e);
        if (Theme.IsDark) Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (!Theme.IsDark) return;
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? SystemColors.Control);
        if (TabCount == 0) return;

        using var pen = new Pen(Theme.Border);
        using var body = new SolidBrush(Theme.RibbonBody);
        int top = GetTabRect(0).Bottom;
        var frame = new Rectangle(0, top, Width - 1, Height - top - 1);
        g.FillRectangle(body, frame);
        g.DrawRectangle(pen, frame);
        for (int i = 0; i < TabCount; i++)
        {
            var r = GetTabRect(i);
            bool selected = i == SelectedIndex;
            if (selected)
            {
                g.FillRectangle(body, r.X, r.Y, r.Width, r.Height + 1);   // 아래쪽 테두리를 지워 본문과 이어지게
                g.DrawLines(pen, [new Point(r.X, r.Bottom), new Point(r.X, r.Y), new Point(r.Right, r.Y), new Point(r.Right, r.Bottom)]);
            }
            TextRenderer.DrawText(g, TabPages[i].Text, Font, r, selected ? Theme.Accent : ForeColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            if (selected && Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(r, -3, -3));
        }
    }
}
