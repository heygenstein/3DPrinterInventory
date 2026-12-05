using PrintInventory.Scanning;
using PrintInventory.Scanning.Scans;
using PrintInventory.Scanning.Security;
using PrintInventory.Services;

namespace PrintInventory.Forms;

// The drawer for the phone (MeshCep): turn the connection on/off, set up the phone once
// (QR code), pair it with the 6-digit code, and see the scans.
public class PhonePanel : Panel
{
    private readonly PhoneConnection phone;
    private readonly System.Windows.Forms.Timer refreshTimer = new System.Windows.Forms.Timer { Interval = 3000 };

    private readonly DrawerHeader header = new DrawerHeader { Title = "Telefon (MeshCep)" };
    private readonly Label statusLabel = new Label { AutoSize = true, Font = DarkTheme.NormalBoldFont, Margin = new Padding(0, 6, 0, 2) };
    private readonly Label hintLabel = CreateWrappingLabel(DarkTheme.MutedTextColor);
    private readonly NeonButton toggleButton = new NeonButton("Bağlantıyı aç", isPrimary: true) { Margin = new Padding(0, 8, 0, 0) };
    private readonly PictureBox qrBox = new PictureBox
    {
        Size = new Size(150, 150),
        SizeMode = PictureBoxSizeMode.Zoom,
        BackColor = Color.White,
        Margin = new Padding(0, 0, 16, 0)
    };
    private readonly Label setupLabel = CreateWrappingLabel(DarkTheme.TextColor, 230);
    private readonly Label codeLabel = new Label
    {
        AutoSize = true,
        Font = new Font("Consolas", 28F, FontStyle.Bold),
        ForeColor = DarkTheme.AccentColor,
        Margin = new Padding(0, 0, 0, 0)
    };
    private readonly Label codeInfoLabel = new Label { AutoSize = true, ForeColor = DarkTheme.MutedTextColor, Margin = new Padding(0, 0, 0, 4) };
    private readonly RowListPanel devicesList = new RowListPanel();
    private readonly RowListPanel scansList = new RowListPanel();

    private string shownSetupUrl = "";
    private string shownListsKey = "";
    private bool isBusy;

    public event EventHandler? CloseRequested;

    public PhonePanel(PhoneConnection phone)
    {
        this.phone = phone;
        BackColor = DarkTheme.CardColor;
        BuildLayout();
        RefreshView();

        refreshTimer.Tick += RefreshTimer_Tick;
        refreshTimer.Start();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            refreshTimer.Dispose();
            qrBox.Image?.Dispose();
            codeLabel.Font.Dispose();
        }
        base.Dispose(disposing);
    }

    private static Label CreateWrappingLabel(Color color, int width = 400)
    {
        return new Label { AutoSize = true, MaximumSize = new Size(width, 0), ForeColor = color, Margin = new Padding(0, 2, 0, 2) };
    }

    private static Label CreateSectionLabel(string text)
    {
        return new Label
        {
            Text = text,
            AutoSize = true,
            Font = DarkTheme.SectionFont,
            ForeColor = DarkTheme.MutedTextColor,
            Margin = new Padding(0, 16, 0, 8)
        };
    }

    private void BuildLayout()
    {
        header.CloseClicked += (_, _) => CloseRequested?.Invoke(this, EventArgs.Empty);
        toggleButton.Click += ToggleButton_Click;

        var setupRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        setupRow.Controls.Add(qrBox);
        setupRow.Controls.Add(setupLabel);

        var codeRow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0) };
        codeRow.Controls.Add(codeLabel);
        codeRow.Controls.Add(codeInfoLabel);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, BackColor = DarkTheme.CardColor };
        void Add(Control control, SizeType sizeType = SizeType.AutoSize, float height = 0)
        {
            layout.RowStyles.Add(new RowStyle(sizeType, height));
            layout.Controls.Add(control, 0, layout.RowCount++);
        }
        Add(header);
        Add(statusLabel);
        Add(hintLabel);
        Add(toggleButton);
        Add(CreateSectionLabel("1. TELEFONDA KURULUM (BİR KEZ)"));
        Add(setupRow);
        Add(CreateSectionLabel("2. EŞLEŞTİRME KODU"));
        Add(codeRow);
        Add(CreateSectionLabel("EŞLEŞMİŞ CİHAZLAR"));
        Add(devicesList, SizeType.Absolute, 136);
        Add(CreateSectionLabel("TARAMALAR"));
        Add(scansList, SizeType.Percent, 100);

        Controls.Add(layout);
    }

    private void RefreshTimer_Tick(object? sender, EventArgs e)
    {
        if (!isBusy)
        {
            RefreshView();
        }
    }

    private void RefreshView()
    {
        ScanServer server = phone.Server;
        bool running = server.IsRunning;
        string? address = server.LocalAddress();

        statusLabel.Text = running ? "●  Açık" : "●  Kapalı";
        statusLabel.ForeColor = running ? DarkTheme.SuccessColor : DarkTheme.MutedTextColor;
        toggleButton.Text = running ? "Bağlantıyı kapat" : "Bağlantıyı aç";

        var hints = new List<string>();
        if (address == null)
        {
            hints.Add("Ev ağı bulunamadı. Bilgisayarın Wi-Fi'a bağlı olduğundan emin olun.");
        }
        else if (running)
        {
            hints.Add($"Telefon uygulaması: {server.AppUrl()}");
        }
        else
        {
            hints.Add("Açınca telefon aynı Wi-Fi'dan bu bilgisayara bağlanabilir. Program kapanınca bağlantı da kapanır.");
        }
        if (!File.Exists(server.Options.CertificateFile))
        {
            hints.Add("Sertifika yok: telefonda uygulama açılmaz. README → \"Telefon bağlantısı\" kurulumundaki " +
                      "tools\\setup-certs.ps1 adımını yapın, sonra bağlantıyı kapatıp açın.");
        }
        if (server.EngineProblem != null)
        {
            hints.Add("Fotogrametri motoru kurulu değil: telefondan fotoğraf yüklenebilir ama 3D modele çevrilemez. " +
                      "Şimdilik hazır STL yüklenebilir.");
        }
        hintLabel.Text = string.Join("\n", hints);

        ShowSetup(server.SetupUrl());

        var (code, expires) = server.Pairing.CurrentCode();
        codeLabel.Text = running ? code : "------";
        codeInfoLabel.Text = running
            ? $"{expires.ToLocalTime():HH:mm} saatine kadar geçerli, bir kez kullanılır."
            : "Bağlantı açıkken görünür.";

        ShowLists(server);
    }

    private void ShowSetup(string? setupUrl)
    {
        if (setupUrl == shownSetupUrl)
        {
            return;
        }
        shownSetupUrl = setupUrl ?? "";
        qrBox.Image?.Dispose();
        qrBox.Image = null;
        if (setupUrl == null)
        {
            setupLabel.Text = "Ev ağı yok.";
            return;
        }

        using (var stream = new MemoryStream(QrCode.Png(setupUrl)))
        using (Image qr = Image.FromStream(stream))
        {
            qrBox.Image = new Bitmap(qr);
        }
        setupLabel.Text = "iPhone'un Kamera uygulamasıyla QR kodu okutun ve açılan sayfadaki adımları izleyin " +
                          "(sertifika, Ana Ekrana Ekle).\n\n" + setupUrl;
    }

    // The lists are built again only when something changed, so the drawer does not flicker.
    private void ShowLists(ScanServer server)
    {
        IReadOnlyList<PairedDevice> devices = server.Pairing.Devices();
        IReadOnlyList<ScanSummary> scans = server.Store.List();
        string key = string.Join("|", devices.Select(d => d.Id)) + "#" +
                     string.Join("|", scans.Select(s => $"{s.Id}:{s.State}:{s.PhotoCount}:{s.Name}"));
        if (key == shownListsKey)
        {
            return;
        }
        shownListsKey = key;

        Clear(devicesList);
        if (devices.Count == 0)
        {
            devicesList.ShowEmptyText("Henüz eşleşmiş telefon yok.");
        }
        foreach (PairedDevice device in devices)
        {
            var row = new ListRow
            {
                Title = device.Name,
                Subtitle = $"Eşleşti: {device.PairedAt:dd.MM.yyyy HH:mm}",
                DotColor = DarkTheme.SuccessColor,
                ShowDeleteButton = true,
                Cursor = Cursors.Default,
                Tag = device.Id
            };
            row.DeleteClicked += DeviceRow_DeleteClicked;
            devicesList.Controls.Add(row);
        }

        Clear(scansList);
        if (scans.Count == 0)
        {
            scansList.ShowEmptyText("Henüz tarama yok. Telefonda \"Yeni tarama\" ile başlayın.");
        }
        foreach (ScanSummary scan in scans)
        {
            (string state, Color color) = scan.State switch
            {
                ScanState.Processing => ("İşleniyor", DarkTheme.AccentColor),
                ScanState.Ready => ("Model hazır", DarkTheme.AccentColor),
                ScanState.Sent => ("Envanterde", DarkTheme.SuccessColor),
                ScanState.Failed => ("Hata", DarkTheme.WarningColor),
                _ => ("Fotoğraf", DarkTheme.MutedTextColor)
            };
            string size = scan.Model is { } m ? $"  ·  {m.WidthMm:0} × {m.DepthMm:0} × {m.HeightMm:0} mm" : "";
            scansList.Controls.Add(new ListRow
            {
                Title = scan.Name,
                Subtitle = $"{scan.CreatedAt:dd.MM.yyyy HH:mm}  ·  {scan.PhotoCount} fotoğraf{size}",
                RightText = state,
                RightTextColor = color,
                RightSubText = scan.Error != null ? "ayrıntı telefonda" : "",
                DotColor = color,
                Cursor = Cursors.Default
            });
        }
    }

    private static void Clear(Control list)
    {
        while (list.Controls.Count > 0)
        {
            Control old = list.Controls[0];
            list.Controls.RemoveAt(0);
            old.Dispose();
        }
    }

    private void DeviceRow_DeleteClicked(object? sender, EventArgs e)
    {
        if (sender is ListRow row && DarkMessageBox.AskYesNo(FindForm(),
                $"\"{row.Title}\" eşleşmesi kaldırılsın mı? Telefon yeniden kod girmeden bağlanamaz.", "Cihazı kaldır"))
        {
            phone.Server.Pairing.Remove((string)row.Tag!);
            RefreshView();
        }
    }

    private async void ToggleButton_Click(object? sender, EventArgs e)
    {
        isBusy = true;
        toggleButton.Enabled = false;
        try
        {
            if (phone.Server.IsRunning)
            {
                await phone.StopAsync();
            }
            else
            {
                await phone.StartAsync();
            }
        }
        catch (InvalidOperationException ex)
        {
            DarkMessageBox.ShowError(FindForm(), ex.Message, "Telefon bağlantısı");
        }
        finally
        {
            toggleButton.Enabled = true;
            isBusy = false;
            if (!IsDisposed)
            {
                RefreshView();
            }
        }
    }
}
