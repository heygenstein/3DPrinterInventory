using Microsoft.EntityFrameworkCore;
using PrintInventory.Data;
using PrintInventory.Services;

namespace PrintInventory.Forms;

// "Baskı Hazırla": pick a spool (or just a material) and the purpose of the part,
// see the recommended slicer settings, and save them as a Creality Slicer profile.
public class PrintPrepareForm : Form
{
    // One line of the "filament" list: a real spool, or a material without a spool.
    private record FilamentChoice(string Text, FilamentMaterial Material, Filament? Filament)
    {
        public override string ToString() => Text;
    }

    private record PurposeChoice(string Text, string ShortName, PrintPurpose Purpose)
    {
        public override string ToString() => Text;
    }

    private readonly SlicerSettingsService settingsService = new SlicerSettingsService();
    private readonly CuraProfileExporter profileExporter = new CuraProfileExporter();

    private readonly ComboBox filamentComboBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ComboBox purposeComboBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly CheckBox supportCheckBox = new CheckBox { Text = "Havada kalan / sarkan kısımlar var", AutoSize = true };
    private readonly CheckBox brimCheckBox = new CheckBox { Text = "Taban küçük veya köşeler kalkabilir", AutoSize = true };

    private readonly TableLayoutPanel resultTable = new TableLayoutPanel { AutoSize = true, ColumnCount = 2 };
    private readonly Label warningLabel = new Label
    {
        AutoSize = true,
        MaximumSize = new Size(420, 0), // wrap long warnings
        ForeColor = DarkTheme.WarningColor
    };

    private SlicerRecommendation? recommendation;

    public PrintPrepareForm()
    {
        Text = "Baskı Hazırla";
        UiTheme.ApplyDialogStyle(this);
        BuildLayout();
        LoadChoices();

        filamentComboBox.SelectedIndexChanged += Input_Changed;
        purposeComboBox.SelectedIndexChanged += Input_Changed;
        supportCheckBox.CheckedChanged += Input_Changed;
        brimCheckBox.CheckedChanged += Input_Changed;
        ShowRecommendation();
    }

    private void BuildLayout()
    {
        TableLayoutPanel fieldsTable = UiTheme.CreateFieldsTable();
        UiTheme.AddFormRow(fieldsTable, "Filament", filamentComboBox);
        UiTheme.AddFormRow(fieldsTable, "Parça ne için?", purposeComboBox);
        UiTheme.AddFormRow(fieldsTable, "Destek", supportCheckBox);
        UiTheme.AddFormRow(fieldsTable, "Tutunma", brimCheckBox);

        resultTable.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 220));
        resultTable.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 200));
        resultTable.Margin = new Padding(0, 16, 0, 8);

        var exportButton = new NeonButton("Profili kaydet…", isPrimary: true);
        exportButton.Click += ExportButton_Click;
        var closeButton = new NeonButton("Kapat", isPrimary: false) { DialogResult = DialogResult.Cancel };

        var buttonsPanel = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.RightToLeft,
            Anchor = AnchorStyles.Right,
            Margin = new Padding(0, 18, 0, 0)
        };
        closeButton.Margin = new Padding(0);
        exportButton.Margin = new Padding(0, 0, 10, 0);
        buttonsPanel.Controls.Add(closeButton);
        buttonsPanel.Controls.Add(exportButton);

        var mainTable = new TableLayoutPanel
        {
            AutoSize = true,
            ColumnCount = 1,
            Padding = new Padding(24, 20, 24, 20)
        };
        mainTable.Controls.Add(fieldsTable);
        mainTable.Controls.Add(resultTable);
        mainTable.Controls.Add(warningLabel);
        mainTable.Controls.Add(buttonsPanel);

        Controls.Add(mainTable);
        CancelButton = closeButton;
    }

    private void LoadChoices()
    {
        using (var db = new AppDbContext())
        {
            List<Spool> spools = db.Spools
                .Include(s => s.Filament)
                .Where(s => !s.IsArchived)
                .OrderBy(s => s.Id)
                .ToList();
            foreach (Spool spool in spools)
            {
                filamentComboBox.Items.Add(new FilamentChoice(
                    $"#{spool.Id} {DisplayText.ForFilament(spool.Filament)}", spool.Filament.Material, spool.Filament));
            }
        }

        // Also usable before any spool is entered.
        foreach (FilamentMaterial material in Enum.GetValues<FilamentMaterial>())
        {
            filamentComboBox.Items.Add(new FilamentChoice(
                $"Makarasız: {DisplayText.ForMaterial(material)}", material, null));
        }
        filamentComboBox.SelectedIndex = 0;

        purposeComboBox.Items.Add(new PurposeChoice("Dekoratif (süs, figür)", "Dekoratif", PrintPurpose.Decorative));
        purposeComboBox.Items.Add(new PurposeChoice("Dayanıklı (yük taşıyacak)", "Dayanıklı", PrintPurpose.Strong));
        purposeComboBox.Items.Add(new PurposeChoice("İnce detay", "Detay", PrintPurpose.Detail));
        purposeComboBox.Items.Add(new PurposeChoice("Hızlı deneme", "Deneme", PrintPurpose.Draft));
        purposeComboBox.SelectedIndex = 0;
    }

    private void Input_Changed(object? sender, EventArgs e)
    {
        ShowRecommendation();
    }

    private void ShowRecommendation()
    {
        var filament = (FilamentChoice)filamentComboBox.SelectedItem!;
        var purpose = (PurposeChoice)purposeComboBox.SelectedItem!;
        recommendation = settingsService.Recommend(
            filament.Material, filament.Filament, purpose.Purpose, supportCheckBox.Checked, brimCheckBox.Checked);

        resultTable.SuspendLayout();
        while (resultTable.Controls.Count > 0)
        {
            Control old = resultTable.Controls[0];
            resultTable.Controls.RemoveAt(0);
            old.Dispose();
        }
        foreach (SlicerSetting setting in recommendation.Settings.Where(s => s.Label != null))
        {
            resultTable.Controls.Add(new Label
            {
                Text = setting.Label,
                AutoSize = true,
                ForeColor = DarkTheme.MutedTextColor,
                Margin = new Padding(0, 2, 0, 2)
            });
            resultTable.Controls.Add(new Label
            {
                Text = FormatForScreen(setting),
                AutoSize = true,
                Font = DarkTheme.NormalBoldFont,
                Margin = new Padding(0, 2, 0, 2)
            });
        }
        resultTable.ResumeLayout();

        warningLabel.Text = string.Join(Environment.NewLine, recommendation.Warnings);
        warningLabel.Visible = recommendation.Warnings.Count > 0;
    }

    private static string FormatForScreen(SlicerSetting setting)
    {
        string value = setting.Value switch
        {
            bool flag => flag ? "Açık" : "Kapalı",
            "grid" => "Izgara (Grid)",
            "gyroid" => "Gyroid",
            "lines" => "Çizgi (Lines)",
            "brim" => "Kenarlık (Brim)",
            "skirt" => "Etek (Skirt)",
            _ => setting.Value.ToString()!
        };
        if (setting.Unit == "%")
        {
            return $"%{value}";
        }
        return $"{value} {setting.Unit}".TrimEnd();
    }

    private void ExportButton_Click(object? sender, EventArgs e)
    {
        var filament = (FilamentChoice)filamentComboBox.SelectedItem!;
        var purpose = (PurposeChoice)purposeComboBox.SelectedItem!;
        string profileName = $"Envanter {DisplayText.ForMaterial(filament.Material)} {purpose.ShortName}";

        using var dialog = new SaveFileDialog
        {
            Filter = "Creality Slicer profili (*.curaprofile)|*.curaprofile",
            FileName = profileName + ".curaprofile"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        profileExporter.Export(dialog.FileName, profileName, recommendation!.Settings);
        DarkMessageBox.ShowInfo(this,
            "Profil kaydedildi. Creality Slicer'da:\n\n" +
            $"1. Malzeme olarak {DisplayText.ForMaterial(filament.Material)} seç.\n" +
            "2. Preferences → Profiles → Import ile bu dosyayı aç.\n" +
            "3. Profili etkinleştir.\n" +
            "4. Elle yaptığın eski değişiklikler profilin önüne geçer; \"Discard current changes\" ile temizle.",
            "Baskı Hazırla");
    }
}
