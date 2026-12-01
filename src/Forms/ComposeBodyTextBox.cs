using System.ComponentModel;
using System.Runtime.InteropServices;

namespace MailClient.Forms;

internal sealed class ComposeBodyTextBox : TextBox
{
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Func<IDataObject, bool>? PasteContent { get; set; }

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
}
