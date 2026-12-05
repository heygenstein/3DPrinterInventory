namespace PrintInventory.Forms;

// A short message in the bottom right corner of the window that disappears by itself.
// Unlike a message box it does not stop what the user is doing.
public class Toast : Label
{
    private readonly System.Windows.Forms.Timer hideTimer = new System.Windows.Forms.Timer { Interval = 6000 };

    public Toast()
    {
        AutoSize = true;
        Visible = false;
        Padding = new Padding(16, 12, 16, 12);
        BackColor = DarkTheme.CardHoverColor;
        ForeColor = DarkTheme.TextColor;
        Font = DarkTheme.NormalBoldFont;
        BorderStyle = BorderStyle.FixedSingle;
        Cursor = Cursors.Hand;
        hideTimer.Tick += (_, _) => HideToast();
        Click += (_, _) => HideToast();
    }

    public void ShowMessage(Form host, string text)
    {
        Text = text;
        if (Parent != host)
        {
            host.Controls.Add(this);
        }
        Left = host.ClientSize.Width - PreferredSize.Width - 24;
        Top = host.ClientSize.Height - PreferredSize.Height - 24;
        Visible = true;
        BringToFront();
        hideTimer.Stop();
        hideTimer.Start();
    }

    private void HideToast()
    {
        hideTimer.Stop();
        Visible = false;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            hideTimer.Dispose();
        }
        base.Dispose(disposing);
    }
}
