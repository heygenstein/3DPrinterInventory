using PrintInventory.Data;
using PrintInventory.Geometry;
using PrintInventory.Services;

namespace PrintInventory.Forms;

// "Baskı Hazırla": drop an STL file (or pick a model from the inventory) and the app says how to
// print it with the spools on the rack and this printer: which side down, support, brim,
// which spool, grams, time, cost and the slicer settings. Without a model it still gives
// the slicer settings for a material, like before.
public class PrintPrepareForm : Form
{
    private const int PreviewWidth = 440, PreviewHeight = 330;

    private enum FilamentKind { Automatic, Spool, MaterialOnly }

    // One line of the "filament" list.
    private record FilamentChoice(string Text, FilamentKind Kind, FilamentMaterial Material, SpoolStatus? Spool)
    {
        public override string ToString() => Text;
    }

    private record PurposeChoice(string Text, string ShortName, PrintPurpose Purpose)
    {
        public override string ToString() => Text;
    }

    private record OrientationChoice(string Text, OrientationResult Orientation)
    {
        public override string ToString() => Text;
    }

    private record ModelChoice(string Text, int? ModelId, string? FilePath)
    {
        public override string ToString() => Text;
    }

    private readonly PrintPlanner planner = new PrintPlanner();
    private readonly SlicerSettingsService settingsService = new SlicerSettingsService();
    private readonly CuraProfileExporter profileExporter = new CuraProfileExporter();
    private readonly ModelLibraryService library = new ModelLibraryService();
    private readonly List<SpoolStatus> spools;
    private readonly Printer printer;

    // Left side
    private readonly ComboBox modelComboBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300 };
    private readonly PictureBox previewBox = new PictureBox
    {
        Size = new Size(PreviewWidth, PreviewHeight),
        BackColor = DarkTheme.InputColor,
        SizeMode = PictureBoxSizeMode.CenterImage,
        AllowDrop = true,
        Margin = new Padding(0, 10, 0, 6)
    };
    private readonly CheckBox overhangCheckBox = new CheckBox { Text = "Sarkan yerleri kırmızı göster", AutoSize = true, Checked = true };
    private readonly InfoList modelInfo = new InfoList { Dock = DockStyle.None, Size = new Size(PreviewWidth, 5 * InfoList.RowHeight) };

    // Right side
    private readonly ComboBox purposeComboBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ComboBox filamentComboBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ComboBox orientationComboBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly CheckBox supportCheckBox = new CheckBox { Text = "Destek kullan (sarkan kısımlar)", AutoSize = true };
    private readonly CheckBox brimCheckBox = new CheckBox { Text = "Kenarlık (brim) ekle", AutoSize = true };
    private readonly InfoList summaryList = new InfoList { Dock = DockStyle.None, Size = new Size(480, 4 * InfoList.RowHeight) };
    private readonly Label reasonLabel = new Label
    {
        AutoSize = true,
        MaximumSize = new Size(480, 0),
        ForeColor = DarkTheme.MutedTextColor,
        Margin = new Padding(0, 4, 0, 4)
    };
    private readonly TableLayoutPanel settingsTable = new TableLayoutPanel { AutoSize = true, ColumnCount = 4, Margin = new Padding(0, 10, 0, 6) };
    private readonly Label notesLabel = new Label
    {
        AutoSize = true,
        MaximumSize = new Size(480, 0),
        ForeColor = DarkTheme.WarningColor,
        Margin = new Padding(0, 4, 0, 0)
    };

    private readonly NeonButton saveStlButton = new NeonButton("Döndürülmüş STL'yi kaydet…", isPrimary: false);
    private readonly NeonButton libraryButton = new NeonButton("Envantere ekle", isPrimary: false);

    private ModelAnalysis? analysis;
    private int? sourceModelId;        // the inventory model the file belongs to, if any
    private List<SpoolOption> rankedSpools = new List<SpoolOption>();
    private PrintPlan? plan;
    private SlicerRecommendation? recommendation;
    private bool isUpdating;           // true while the code itself changes the inputs
    private int renderVersion;         // a newer render makes older ones useless
    private string placeholderText = "STL dosyasını buraya sürükleyin\nveya yukarıdan seçin";

    public PrintPrepareForm(int? modelId = null)
    {
        Text = "Baskı Hazırla";
        UiTheme.ApplyDialogStyle(this);
        AllowDrop = true;

        spools = new DashboardService().GetActiveSpools();
        using (var db = new AppDbContext())
        {
            printer = db.Printers.OrderBy(p => p.Id).FirstOrDefault()
                      ?? new Printer { Name = "Yazıcı", BuildVolumeXMm = 220, BuildVolumeYMm = 220, BuildVolumeZMm = 270 };
        }

        BuildLayout();
        LoadChoices();

        modelComboBox.SelectedIndexChanged += ModelComboBox_SelectedIndexChanged;
        purposeComboBox.SelectedIndexChanged += Input_Changed;
        filamentComboBox.SelectedIndexChanged += FilamentComboBox_SelectedIndexChanged;
        orientationComboBox.SelectedIndexChanged += OrientationComboBox_SelectedIndexChanged;
        supportCheckBox.CheckedChanged += Input_Changed;
        brimCheckBox.CheckedChanged += Input_Changed;
        overhangCheckBox.CheckedChanged += OverhangCheckBox_CheckedChanged;
        previewBox.Paint += PreviewBox_Paint;
        previewBox.DragEnter += File_DragEnter;
        previewBox.DragDrop += File_DragDrop;
        DragEnter += File_DragEnter;
        DragDrop += File_DragDrop;

        ShowRecommendation();

        if (modelId != null)
        {
            SelectModel(modelId.Value);
        }
    }

    // ----- Layout -----

    private void BuildLayout()
    {
        var browseButton = new NeonButton("STL seç…", isPrimary: true) { Margin = new Padding(0, 0, 10, 0) };
        browseButton.Click += BrowseButton_Click;
        UiTheme.StyleInput(modelComboBox);
        modelComboBox.Margin = new Padding(0, 5, 0, 0);
        var sourceRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        sourceRow.Controls.Add(browseButton);
        sourceRow.Controls.Add(modelComboBox);

        var leftColumn = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Margin = new Padding(0, 0, 28, 0)
        };
        leftColumn.Controls.Add(sourceRow);
        leftColumn.Controls.Add(previewBox);
        leftColumn.Controls.Add(overhangCheckBox);
        modelInfo.Margin = new Padding(0, 8, 0, 0);
        leftColumn.Controls.Add(modelInfo);

        TableLayoutPanel fieldsTable = UiTheme.CreateFieldsTable();
        UiTheme.AddFormRow(fieldsTable, "Parça ne için?", purposeComboBox);
        UiTheme.AddFormRow(fieldsTable, "Filament", filamentComboBox);
        UiTheme.AddFormRow(fieldsTable, "Tablaya yerleşim", orientationComboBox);
        UiTheme.AddFormRow(fieldsTable, "Destek", supportCheckBox);
        UiTheme.AddFormRow(fieldsTable, "Tutunma", brimCheckBox);
        foreach (ComboBox comboBox in new[] { purposeComboBox, filamentComboBox, orientationComboBox })
        {
            comboBox.Width = 330;
        }

        for (int i = 0; i < 4; i++)
        {
            settingsTable.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        }

        var rightColumn = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Margin = new Padding(0)
        };
        rightColumn.Controls.Add(fieldsTable);
        rightColumn.Controls.Add(CreateSectionLabel("ÖNERİ"));
        rightColumn.Controls.Add(summaryList);
        rightColumn.Controls.Add(reasonLabel);
        rightColumn.Controls.Add(CreateSectionLabel("DİLİMLEYİCİ AYARLARI"));
        rightColumn.Controls.Add(settingsTable);
        rightColumn.Controls.Add(notesLabel);

        var columns = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, RowCount = 1, Margin = new Padding(0) };
        columns.Controls.Add(leftColumn, 0, 0);
        columns.Controls.Add(rightColumn, 1, 0);

        var exportButton = new NeonButton("Profili kaydet…", isPrimary: true);
        exportButton.Click += ExportButton_Click;
        saveStlButton.Click += SaveStlButton_Click;
        libraryButton.Click += LibraryButton_Click;
        var closeButton = new NeonButton("Kapat", isPrimary: false) { DialogResult = DialogResult.Cancel };

        var buttonsPanel = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.RightToLeft,
            Anchor = AnchorStyles.Right,
            Margin = new Padding(0, 18, 0, 0)
        };
        closeButton.Margin = new Padding(0);
        foreach (Button button in new Button[] { exportButton, libraryButton, saveStlButton })
        {
            button.Margin = new Padding(0, 0, 10, 0);
        }
        buttonsPanel.Controls.Add(closeButton);
        buttonsPanel.Controls.Add(exportButton);
        buttonsPanel.Controls.Add(libraryButton);
        buttonsPanel.Controls.Add(saveStlButton);

        var mainTable = new TableLayoutPanel
        {
            AutoSize = true,
            ColumnCount = 1,
            Padding = new Padding(24, 20, 24, 20)
        };
        mainTable.Controls.Add(columns);
        mainTable.Controls.Add(buttonsPanel);

        Controls.Add(mainTable);
        CancelButton = closeButton;
    }

    private static Label CreateSectionLabel(string text)
    {
        return new Label
        {
            Text = text,
            AutoSize = true,
            Font = DarkTheme.SectionFont,
            ForeColor = DarkTheme.MutedTextColor,
            Margin = new Padding(0, 16, 0, 6)
        };
    }

    private void LoadChoices()
    {
        isUpdating = true;

        modelComboBox.Items.Add(new ModelChoice("Envanterden model…", null, null));
        using (var db = new AppDbContext())
        {
            List<PrintModel> models = db.PrintModels.OrderBy(m => m.Name.ToLower()).ToList();
            foreach (PrintModel model in models)
            {
                if (model.FilePath != null && model.FilePath.EndsWith(".stl", StringComparison.OrdinalIgnoreCase))
                {
                    modelComboBox.Items.Add(new ModelChoice(model.Name, model.Id, model.FilePath));
                }
            }
        }
        modelComboBox.SelectedIndex = 0;

        purposeComboBox.Items.Add(new PurposeChoice("Dekoratif (süs, figür)", "Dekoratif", PrintPurpose.Decorative));
        purposeComboBox.Items.Add(new PurposeChoice("Dayanıklı (yük taşıyacak)", "Dayanıklı", PrintPurpose.Strong));
        purposeComboBox.Items.Add(new PurposeChoice("İnce detay", "Detay", PrintPurpose.Detail));
        purposeComboBox.Items.Add(new PurposeChoice("Hızlı deneme", "Deneme", PrintPurpose.Draft));
        purposeComboBox.Items.Add(new PurposeChoice("Esnek (conta, kılıf)", "Esnek", PrintPurpose.Flexible));
        purposeComboBox.SelectedIndex = 0;

        FillFilamentChoices();
        orientationComboBox.Enabled = false;
        isUpdating = false;
    }

    // With a model the first line is "Automatic" (the planner picks the spool).
    private void FillFilamentChoices()
    {
        object? selected = filamentComboBox.SelectedItem;
        filamentComboBox.Items.Clear();
        if (analysis != null && spools.Count > 0)
        {
            filamentComboBox.Items.Add(new FilamentChoice("Otomatik: en uygun makara", FilamentKind.Automatic, FilamentMaterial.PLA, null));
        }
        foreach (SpoolStatus spool in spools)
        {
            filamentComboBox.Items.Add(new FilamentChoice(
                $"#{spool.Spool.Id} {DisplayText.ForFilament(spool.Spool.Filament)} · {Math.Max(0, spool.RemainingGrams):0} g",
                FilamentKind.Spool, spool.Spool.Filament.Material, spool));
        }
        // Also usable before any spool is entered.
        foreach (FilamentMaterial material in Enum.GetValues<FilamentMaterial>())
        {
            filamentComboBox.Items.Add(new FilamentChoice(
                $"Makarasız: {DisplayText.ForMaterial(material)}", FilamentKind.MaterialOnly, material, null));
        }

        // Keep a spool the user chose; otherwise start with the first line.
        int keep = selected is FilamentChoice { Kind: not FilamentKind.Automatic } old ? filamentComboBox.Items.IndexOf(old) : -1;
        filamentComboBox.SelectedIndex = keep >= 0 ? keep : 0;
    }

    // ----- Loading a model -----

    private async void BrowseButton_Click(object? sender, EventArgs e)
    {
        using var dialog = new OpenFileDialog
        {
            Title = "STL dosyasını seçin",
            Filter = "STL dosyaları (*.stl)|*.stl"
        };
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            await LoadModelAsync(dialog.FileName, null);
        }
    }

    private void File_DragEnter(object? sender, DragEventArgs e)
    {
        e.Effect = GetDroppedStl(e) != null ? DragDropEffects.Copy : DragDropEffects.None;
    }

    private async void File_DragDrop(object? sender, DragEventArgs e)
    {
        if (GetDroppedStl(e) is string path)
        {
            await LoadModelAsync(path, null);
        }
    }

    private static string? GetDroppedStl(DragEventArgs e)
    {
        return e.Data?.GetData(DataFormats.FileDrop) is string[] { Length: 1 } files
               && files[0].EndsWith(".stl", StringComparison.OrdinalIgnoreCase)
            ? files[0]
            : null;
    }

    private async void ModelComboBox_SelectedIndexChanged(object? sender, EventArgs e)
    {
        if (isUpdating || modelComboBox.SelectedItem is not ModelChoice { ModelId: int id, FilePath: string path })
        {
            return;
        }
        if (!File.Exists(path))
        {
            DarkMessageBox.ShowWarning(this, $"Modelin dosyası bulunamadı:\n{path}", "Baskı Hazırla");
            return;
        }
        await LoadModelAsync(path, id);
    }

    private void SelectModel(int modelId)
    {
        foreach (object item in modelComboBox.Items)
        {
            if (item is ModelChoice choice && choice.ModelId == modelId)
            {
                modelComboBox.SelectedItem = choice; // loads it
                return;
            }
        }
    }

    private async Task LoadModelAsync(string path, int? modelId)
    {
        placeholderText = "Model inceleniyor…";
        SetImage(null);
        UseWaitCursor = true;
        Enabled = false;
        try
        {
            analysis = await Task.Run(() => ModelAnalysis.Load(path, printer));
            sourceModelId = modelId;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            placeholderText = "STL dosyasını buraya sürükleyin\nveya yukarıdan seçin";
            previewBox.Invalidate();
            DarkMessageBox.ShowWarning(this, $"Model açılamadı:\n{ex.Message}", "Baskı Hazırla");
            return;
        }
        finally
        {
            Enabled = true;
            UseWaitCursor = false;
        }

        isUpdating = true;
        if (modelId == null)
        {
            modelComboBox.SelectedIndex = 0;
        }
        FillFilamentChoices();
        orientationComboBox.Items.Clear();
        for (int i = 0; i < analysis.Orientations.Count; i++)
        {
            OrientationResult o = analysis.Orientations[i];
            orientationComboBox.Items.Add(new OrientationChoice(DescribeOrientation(o, i == 0), o));
        }
        orientationComboBox.SelectedIndex = 0;
        orientationComboBox.Enabled = true;
        isUpdating = false;

        ApplyAutomaticChoices();
        ShowModelInfo();
        ShowRecommendation();
        RenderPreview();
    }

    private static string DescribeOrientation(OrientationResult o, bool isBest)
    {
        string support = o.SupportAreaMm2 > 30 ? $"destek {o.SupportAreaMm2 / 100:0.#} cm²" : "destek yok";
        string fit = o.FitsBed ? "" : " · SIĞMIYOR";
        return $"{(isBest ? "★ " : "")}{o.Description} · {support} · {o.Size.Z:0} mm yükseklik{fit}";
    }

    // Support and brim follow the chosen side and material; the user can still change them.
    private void ApplyAutomaticChoices()
    {
        if (analysis == null || orientationComboBox.SelectedItem is not OrientationChoice choice)
        {
            return;
        }
        isUpdating = true;
        supportCheckBox.Checked = PrintPlanner.SuggestSupport(choice.Orientation);
        UpdateRanking(); // "Automatic" may pick another spool (and material) for this side
        brimCheckBox.Checked = PrintPlanner.SuggestBrim(choice.Orientation, SelectedSource().Material);
        isUpdating = false;
    }

    private void UpdateRanking()
    {
        if (analysis != null && orientationComboBox.SelectedItem is OrientationChoice choice)
        {
            var purpose = (PurposeChoice)purposeComboBox.SelectedItem!;
            rankedSpools = planner.RankSpools(analysis, choice.Orientation, purpose.Purpose, spools, supportCheckBox.Checked);
        }
    }

    private void ShowModelInfo()
    {
        if (analysis == null || orientationComboBox.SelectedItem is not OrientationChoice choice)
        {
            return;
        }
        System.Numerics.Vector3 size = choice.Orientation.Size;
        modelInfo.SetRows(new List<InfoRow>
        {
            new InfoRow("Dosya", Shorten(Path.GetFileName(analysis.SourcePath), 40)),
            new InfoRow("Boyut (G × D × Y)", $"{size.X:0.#} × {size.Y:0.#} × {size.Z:0.#} mm",
                choice.Orientation.FitsBed ? DarkTheme.TextColor : DarkTheme.WarningColor),
            new InfoRow("Hacim", $"{analysis.VolumeMm3 / 1000:0.#} cm³"),
            new InfoRow("Yüzey kapalı mı", analysis.IsWatertight ? "Evet" : "Hayır (delikler var)",
                analysis.IsWatertight ? DarkTheme.TextColor : DarkTheme.WarningColor),
            new InfoRow("Üçgen / parça", $"{analysis.Mesh.TriangleCount:N0} / {analysis.BodyCount}")
        });
    }

    private static string Shorten(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";

    // ----- Inputs -----

    private void Input_Changed(object? sender, EventArgs e)
    {
        if (!isUpdating)
        {
            ShowRecommendation();
        }
    }

    private void FilamentComboBox_SelectedIndexChanged(object? sender, EventArgs e)
    {
        if (isUpdating)
        {
            return;
        }
        // ABS/ASA want a brim; only the brim follows the material, the support stays as it is.
        if (analysis != null && orientationComboBox.SelectedItem is OrientationChoice choice)
        {
            isUpdating = true;
            UpdateRanking();
            brimCheckBox.Checked = PrintPlanner.SuggestBrim(choice.Orientation, SelectedSource().Material);
            isUpdating = false;
        }
        ShowRecommendation();
        RenderPreview(); // the model is drawn in the filament's color
    }

    private void OrientationComboBox_SelectedIndexChanged(object? sender, EventArgs e)
    {
        if (isUpdating)
        {
            return;
        }
        ApplyAutomaticChoices();
        ShowModelInfo();
        ShowRecommendation();
        RenderPreview();
    }

    private void OverhangCheckBox_CheckedChanged(object? sender, EventArgs e)
    {
        RenderPreview();
    }

    // The filament to plan with. "Automatic" means the best ranked spool.
    private FilamentSource SelectedSource()
    {
        var choice = (FilamentChoice)filamentComboBox.SelectedItem!;
        switch (choice.Kind)
        {
            case FilamentKind.Automatic:
                SpoolStatus? best = rankedSpools.FirstOrDefault()?.Spool;
                return best != null
                    ? new FilamentSource(best.Spool.Filament.Material, best.Spool.Filament, best)
                    : new FilamentSource(FilamentMaterial.PLA, null, null);
            case FilamentKind.Spool:
                return new FilamentSource(choice.Material, choice.Spool!.Spool.Filament, choice.Spool);
            default:
                return new FilamentSource(choice.Material, null, null);
        }
    }

    // ----- Recommendation -----

    private void ShowRecommendation()
    {
        var purpose = (PurposeChoice)purposeComboBox.SelectedItem!;
        plan = null;

        if (analysis != null && orientationComboBox.SelectedItem is OrientationChoice orientation)
        {
            UpdateRanking();
            FilamentSource source = SelectedSource();
            plan = planner.Plan(analysis, orientation.Orientation, purpose.Purpose, source, supportCheckBox.Checked, brimCheckBox.Checked);
            recommendation = plan.Slicer;
            ShowPlan(plan);
        }
        else
        {
            FilamentSource source = SelectedSource();
            recommendation = settingsService.Recommend(source.Material, source.Filament, purpose.Purpose,
                supportCheckBox.Checked, brimCheckBox.Checked);
            summaryList.SetRows(new List<InfoRow>
            {
                new InfoRow("Model", "seçilmedi", DarkTheme.MutedTextColor),
                new InfoRow("Tahmini malzeme", "-"),
                new InfoRow("Tahmini süre", "-"),
                new InfoRow("Tahmini maliyet", "-")
            });
            reasonLabel.Text = "Bir STL seçerseniz yön, destek, makara, gram, süre ve maliyet de hesaplanır.";
            notesLabel.Text = string.Join(Environment.NewLine, recommendation.Warnings);
        }

        saveStlButton.Enabled = analysis != null;
        libraryButton.Enabled = analysis != null;
        libraryButton.Text = sourceModelId != null ? "Tahminleri modele kaydet" : "Envantere ekle";
        ShowSettings(recommendation);
    }

    private void ShowPlan(PrintPlan plan)
    {
        var choice = (FilamentChoice)filamentComboBox.SelectedItem!;
        SpoolStatus? spool = plan.Filament.Spool;
        string filamentText = spool != null
            ? $"#{spool.Spool.Id} {DisplayText.ForFilament(spool.Spool.Filament)}"
            : $"{DisplayText.ForMaterial(plan.Filament.Material)} (makarasız)";
        if (choice.Kind == FilamentKind.Automatic && spool != null)
        {
            filamentText = "★ " + filamentText;
        }

        summaryList.SetRows(new List<InfoRow>
        {
            new InfoRow("Makara", Shorten(filamentText, 44), DarkTheme.AccentColor),
            new InfoRow("Tahmini malzeme", $"{plan.Estimate.Grams:0} g  ·  {plan.Estimate.FilamentMeters:0.0} m"),
            new InfoRow("Tahmini süre", DisplayText.FormatDuration(plan.Estimate.Minutes)),
            new InfoRow("Tahmini maliyet", plan.Cost is decimal cost ? $"{cost:0.00}" : "-")
        });

        SpoolOption? option = spool != null ? rankedSpools.FirstOrDefault(o => o.Spool.Spool.Id == spool.Spool.Id) : null;
        string reason = option?.Reason ?? (spools.Count == 0 ? "Rafta makara yok; malzemeye göre önerildi." : "");
        if (choice.Kind == FilamentKind.Automatic && rankedSpools.Count > 0 && !rankedSpools[0].HasEnough)
        {
            reason = "Hiçbir makarada yeterli filament yok. " + reason;
        }
        reasonLabel.Text = reason + "\nTahminler ±%30 olabilir; kesin değeri dilimleyici verir.";

        notesLabel.Text = string.Join(Environment.NewLine, plan.Notes.Concat(plan.Slicer.Warnings));
    }

    private void ShowSettings(SlicerRecommendation recommendation)
    {
        settingsTable.SuspendLayout();
        while (settingsTable.Controls.Count > 0)
        {
            Control old = settingsTable.Controls[0];
            settingsTable.Controls.RemoveAt(0);
            old.Dispose();
        }
        foreach (SlicerSetting setting in recommendation.Settings.Where(s => s.Label != null))
        {
            settingsTable.Controls.Add(new Label
            {
                Text = setting.Label,
                AutoSize = true,
                ForeColor = DarkTheme.MutedTextColor,
                Margin = new Padding(0, 2, 10, 2)
            });
            settingsTable.Controls.Add(new Label
            {
                Text = FormatForScreen(setting),
                AutoSize = true,
                Font = DarkTheme.NormalBoldFont,
                Margin = new Padding(0, 2, 24, 2)
            });
        }
        settingsTable.ResumeLayout();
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

    // ----- Preview -----

    private async void RenderPreview()
    {
        if (analysis == null || orientationComboBox.SelectedItem is not OrientationChoice choice)
        {
            return;
        }
        int version = ++renderVersion;
        Color color = DarkTheme.AccentColor;
        if (SelectedSource().Filament is Filament filament)
        {
            color = DarkTheme.GetVisibleColor(HexColor.ToColor(filament.ColorHex));
        }
        var options = new RenderOptions(PreviewWidth, PreviewHeight,
            ModelColor: color.ToArgb(),
            BackgroundColor: DarkTheme.InputColor.ToArgb(),
            OverhangColor: DarkTheme.WarningColor.ToArgb(),
            HighlightOverhangs: overhangCheckBox.Checked,
            Bed: analysis.Bed);
        Mesh mesh = analysis.Mesh;

        RasterImage image = await Task.Run(() => MeshRenderer.Render(mesh, choice.Orientation.Rotation, options));
        if (version == renderVersion && !IsDisposed)
        {
            SetImage(RasterImageConverter.ToBitmap(image));
        }
    }

    private void SetImage(Image? image)
    {
        Image? old = previewBox.Image;
        previewBox.Image = image;
        old?.Dispose();
        previewBox.Invalidate();
    }

    private void PreviewBox_Paint(object? sender, PaintEventArgs e)
    {
        if (previewBox.Image == null)
        {
            DarkTheme.DrawText(e.Graphics, placeholderText, DarkTheme.NormalFont, previewBox.ClientRectangle,
                DarkTheme.MutedTextColor, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
        }
    }

    // ----- Buttons -----

    private void SaveStlButton_Click(object? sender, EventArgs e)
    {
        if (analysis == null || orientationComboBox.SelectedItem is not OrientationChoice choice)
        {
            return;
        }
        using var dialog = new SaveFileDialog
        {
            Filter = "STL dosyası (*.stl)|*.stl",
            FileName = Path.GetFileNameWithoutExtension(analysis.SourcePath) + "_baski.stl"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }
        StlFile.WriteBinary(dialog.FileName, analysis.Mesh.Transform(choice.Orientation.Rotation).PlaceOnBed());
        DarkMessageBox.ShowInfo(this,
            "STL kaydedildi. Bu dosyayı Creality Slicer'da açtığınızda model zaten doğru yüzüyle tablada durur.",
            "Baskı Hazırla");
    }

    private void LibraryButton_Click(object? sender, EventArgs e)
    {
        if (analysis == null || plan == null)
        {
            return;
        }

        if (sourceModelId != null)
        {
            library.UpdateEstimates(sourceModelId.Value, plan.Estimate.Grams, plan.Estimate.Minutes,
                analysis.Mesh, plan.Orientation.Rotation);
            DarkMessageBox.ShowInfo(this, "Tahmini gram ve süre modele kaydedildi.", "Baskı Hazırla");
            return;
        }

        // The model is stored turned the way it should be printed.
        PrintModel model = library.Add(
            Path.GetFileNameWithoutExtension(analysis.SourcePath),
            null,
            analysis.Mesh.Transform(plan.Orientation.Rotation),
            plan.Estimate.Grams,
            plan.Estimate.Minutes);
        sourceModelId = model.Id;
        ShowRecommendation();

        // Let the user give it a better name or notes right away.
        using var dialog = new ModelEditForm(model.Id);
        dialog.ShowDialog(this);
    }

    private void ExportButton_Click(object? sender, EventArgs e)
    {
        FilamentSource source = SelectedSource();
        var purpose = (PurposeChoice)purposeComboBox.SelectedItem!;
        string profileName = $"Envanter {DisplayText.ForMaterial(source.Material)} {purpose.ShortName}";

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
            $"1. Malzeme olarak {DisplayText.ForMaterial(source.Material)} seç.\n" +
            "2. Preferences → Profiles → Import ile bu dosyayı aç.\n" +
            "3. Profili etkinleştir.\n" +
            "4. Elle yaptığın eski değişiklikler profilin önüne geçer; \"Discard current changes\" ile temizle.",
            "Baskı Hazırla");
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        previewBox.Image?.Dispose();
        base.OnFormClosed(e);
    }
}
