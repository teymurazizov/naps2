using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Printing;
using NAPS2.Images.Gdi;
using Eto.Forms;
using EtoDrawing = Eto.Drawing;
using Gdi = System.Drawing;

namespace NAPS2.ImportExport;

public enum CustomMarginPreset
{
    Default,
    None,
    Minimum,
    Custom
}

public enum CustomScaleMode
{
    FitToPage,
    FillPage,
    ActualSize,
    Custom
}

public enum PagePlacement
{
    TopLeft,
    TopCenter,
    TopRight,
    MiddleLeft,
    Center,
    MiddleRight,
    BottomLeft,
    BottomCenter,
    BottomRight
}

public enum PageRangeOption
{
    All,
    Selected,
    Custom
}

public class CustomPrintSettings
{
    public string PrinterName { get; set; } = string.Empty;
    public int Copies { get; set; } = 1;
    public string PaperSizeName { get; set; } = "A4";
    public bool Landscape { get; set; }
    public bool AutoRotate { get; set; } = true;
    public bool Grayscale { get; set; }

    public CustomMarginPreset MarginPreset { get; set; } = CustomMarginPreset.Default;
    public float MarginTopMm { get; set; } = 10f;
    public float MarginRightMm { get; set; } = 10f;
    public float MarginBottomMm { get; set; } = 10f;
    public float MarginLeftMm { get; set; } = 10f;

    public CustomScaleMode ScaleMode { get; set; } = CustomScaleMode.FitToPage;
    public float CustomScalePercent { get; set; } = 100f;
    public PagePlacement Placement { get; set; } = PagePlacement.Center;

    public PageRangeOption RangeOption { get; set; } = PageRangeOption.All;
    public string CustomPageRange { get; set; } = string.Empty;

    public CustomPrintSettings Clone() => (CustomPrintSettings) MemberwiseClone();

    public void ApplyMarginPreset()
    {
        switch (MarginPreset)
        {
            case CustomMarginPreset.None:
                MarginTopMm = MarginRightMm = MarginBottomMm = MarginLeftMm = 0f;
                break;
            case CustomMarginPreset.Minimum:
                MarginTopMm = MarginRightMm = MarginBottomMm = MarginLeftMm = 5f;
                break;
            case CustomMarginPreset.Default:
                MarginTopMm = MarginRightMm = MarginBottomMm = MarginLeftMm = 10f;
                break;
            case CustomMarginPreset.Custom:
                break;
        }
    }
}

/// <summary>
/// Chrome-style Print Preview & Settings dialog built in Eto.Forms.
/// Shares the exact GDI+ rendering logic with PrintDocumentPrinter for WYSIWYG output.
/// </summary>
public class CustomPrintForm : Dialog<bool>
{
    private static CustomPrintSettings? _lastSettings;

    private readonly IList<ProcessedImage> _allImages;
    private readonly IList<ProcessedImage> _selectedImages;
    private readonly PrintDocument _probeDocument = new();

    private readonly Eto.Forms.ImageView _previewImageView = new();
    private readonly Label _pageCounterLabel = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _prevPageButton = new() { Text = "◀", Width = 36 };
    private readonly Button _nextPageButton = new() { Text = "▶", Width = 36 };
    private readonly Label _paperInfoLabel = new() { TextColor = EtoDrawing.Colors.Gray };

    private readonly DropDown _printerDropDown = new();
    private readonly DropDown _rangeDropDown = new();
    private readonly TextBox _customRangeBox = new() { PlaceholderText = "Məs: 1-3, 5" };
    private readonly NumericStepper _copiesStepper = new() { MinValue = 1, MaxValue = 999, DecimalPlaces = 0, Value = 1 };
    private readonly DropDown _orientationDropDown = new();
    private readonly CheckBox _autoRotateCheck = new() { Text = "Səhifəyə görə avtomatik döndər" };
    private readonly DropDown _paperSizeDropDown = new();
    private readonly DropDown _colorDropDown = new();

    private readonly DropDown _marginPresetDropDown = new();
    private readonly Panel _customMarginsPanel = new();
    private readonly NumericStepper _marginTop = CreateMmStepper(10);
    private readonly NumericStepper _marginRight = CreateMmStepper(10);
    private readonly NumericStepper _marginBottom = CreateMmStepper(10);
    private readonly NumericStepper _marginLeft = CreateMmStepper(10);

    private readonly DropDown _scaleModeDropDown = new();
    private readonly NumericStepper _scalePercentStepper = new()
    {
        MinValue = 10, MaxValue = 400, Increment = 5, DecimalPlaces = 0, Value = 100
    };
    private readonly Panel _customScalePanel = new();
    private readonly Button[,] _placementButtons = new Button[3, 3];

    private readonly List<PaperSize> _availablePaperSizes = [];
    private List<ProcessedImage> _previewPages = [];
    private int _currentPreviewIndex;
    private bool _suppressUpdates = true;

    public CustomPrintSettings ResultSettings { get; private set; }

    public CustomPrintForm(IList<ProcessedImage> images, IList<ProcessedImage> selectedImages)
    {
        _allImages = images;
        _selectedImages = selectedImages;

        ResultSettings = _lastSettings?.Clone() ?? new CustomPrintSettings();
        if (selectedImages.Count > 1 && selectedImages.Count < images.Count)
        {
            ResultSettings.RangeOption = PageRangeOption.Selected;
        }
        else if (ResultSettings.RangeOption == PageRangeOption.Selected && selectedImages.Count == 0)
        {
            ResultSettings.RangeOption = PageRangeOption.All;
        }

        Title = "Çap (Print Preview)";
        MinimumSize = new EtoDrawing.Size(960, 680);
        Size = new EtoDrawing.Size(1100, 740);
        Resizable = true;

        BuildControls();
        BuildLayout();
        LoadInitialState();
        WireEvents();

        _suppressUpdates = false;
        RebuildPreviewList();
        RenderPreview();
    }

    private static NumericStepper CreateMmStepper(double defaultVal) => new()
    {
        MinValue = 0,
        MaxValue = 100,
        Increment = 1,
        DecimalPlaces = 1,
        Value = defaultVal,
        Width = 72
    };

    private void BuildControls()
    {
        // Printers
        var defaultPrinter = new PrinterSettings().PrinterName;
        foreach (string printer in PrinterSettings.InstalledPrinters)
        {
            _printerDropDown.Items.Add(printer);
        }

        if (!string.IsNullOrEmpty(ResultSettings.PrinterName) &&
            _printerDropDown.Items.Any(i => i.Text == ResultSettings.PrinterName))
        {
            _printerDropDown.SelectedKey = ResultSettings.PrinterName;
        }
        else if (!string.IsNullOrEmpty(defaultPrinter) &&
                 _printerDropDown.Items.Any(i => i.Text == defaultPrinter))
        {
            _printerDropDown.SelectedKey = defaultPrinter;
            ResultSettings.PrinterName = defaultPrinter;
        }
        else if (_printerDropDown.Items.Count > 0)
        {
            _printerDropDown.SelectedIndex = 0;
            ResultSettings.PrinterName = _printerDropDown.SelectedKey;
        }

        // Page range
        _rangeDropDown.Items.Add("Bütün səhifələr", nameof(PageRangeOption.All));
        if (_selectedImages.Count > 0)
        {
            _rangeDropDown.Items.Add($"Seçilmişlər ({_selectedImages.Count})", nameof(PageRangeOption.Selected));
        }
        _rangeDropDown.Items.Add("Xüsusi aralıq", nameof(PageRangeOption.Custom));

        // Orientation
        _orientationDropDown.Items.Add("Portret (Şaquli)", "portrait");
        _orientationDropDown.Items.Add("Landscape (Üfüqi)", "landscape");

        // Color
        _colorDropDown.Items.Add("Rəngli", "color");
        _colorDropDown.Items.Add("Ağ-qara (Grayscale)", "gray");

        // Margins
        _marginPresetDropDown.Items.Add("Standart (10 mm)", nameof(CustomMarginPreset.Default));
        _marginPresetDropDown.Items.Add("Yoxdur (0 mm)", nameof(CustomMarginPreset.None));
        _marginPresetDropDown.Items.Add("Minimum (5 mm)", nameof(CustomMarginPreset.Minimum));
        _marginPresetDropDown.Items.Add("Xüsusi (Custom)", nameof(CustomMarginPreset.Custom));

        _customMarginsPanel.Content = new TableLayout
        {
            Spacing = new EtoDrawing.Size(6, 4),
            Rows =
            {
                new TableRow(new Label { Text = "Yuxarı (mm)" }, _marginTop, new Label { Text = "Sağ (mm)" }, _marginRight),
                new TableRow(new Label { Text = "Aşağı (mm)" }, _marginBottom, new Label { Text = "Sol (mm)" }, _marginLeft)
            }
        };

        // Scale
        _scaleModeDropDown.Items.Add("Vərəqə sığdır (Fit)", nameof(CustomScaleMode.FitToPage));
        _scaleModeDropDown.Items.Add("Vərəqi doldur (Fill)", nameof(CustomScaleMode.FillPage));
        _scaleModeDropDown.Items.Add("Real ölçü (100%)", nameof(CustomScaleMode.ActualSize));
        _scaleModeDropDown.Items.Add("Xüsusi (%)", nameof(CustomScaleMode.Custom));

        _customScalePanel.Content = new StackLayout
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalContentAlignment = VerticalAlignment.Center,
            Items = { new Label { Text = "Miqyas (%):" }, _scalePercentStepper }
        };

        // 3x3 placement grid
        string[,] glyphs =
        {
            { "↖", "↑", "↗" },
            { "←", "●", "→" },
            { "↙", "↓", "↘" }
        };
        for (int r = 0; r < 3; r++)
        {
            for (int c = 0; c < 3; c++)
            {
                var placement = (PagePlacement) (r * 3 + c);
                var btn = new Button
                {
                    Text = glyphs[r, c],
                    Size = new EtoDrawing.Size(34, 28),
                    Tag = placement
                };
                btn.Click += (_, _) =>
                {
                    ResultSettings.Placement = placement;
                    UpdatePlacementButtons();
                    RenderPreview();
                };
                _placementButtons[r, c] = btn;
            }
        }
    }

    private void BuildLayout()
    {
        var previewNav = new StackLayout
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Padding = new EtoDrawing.Padding(8, 6),
            VerticalContentAlignment = VerticalAlignment.Center,
            Items =
            {
                _prevPageButton,
                _pageCounterLabel,
                _nextPageButton,
                new StackLayoutItem(null, true),
                _paperInfoLabel
            }
        };

        var previewContainer = new Panel
        {
            BackgroundColor = EtoDrawing.Color.FromArgb(0x52, 0x56, 0x59),
            Padding = 16,
            Content = _previewImageView
        };

        var leftPane = new TableLayout
        {
            Rows =
            {
                new TableRow(new TableCell(previewContainer, true)) { ScaleHeight = true },
                new TableRow(previewNav)
            }
        };

        var placementGrid = new TableLayout
        {
            Spacing = new EtoDrawing.Size(3, 3),
            Rows =
            {
                new TableRow(_placementButtons[0, 0], _placementButtons[0, 1], _placementButtons[0, 2]),
                new TableRow(_placementButtons[1, 0], _placementButtons[1, 1], _placementButtons[1, 2]),
                new TableRow(_placementButtons[2, 0], _placementButtons[2, 1], _placementButtons[2, 2])
            }
        };

        var settingsContent = new StackLayout
        {
            Orientation = Orientation.Vertical,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 8,
            Padding = new EtoDrawing.Padding(12, 10),
            Items =
            {
                new Label { Text = "Printer", Font = EtoDrawing.SystemFonts.Bold() },
                _printerDropDown,

                new Label { Text = "Səhifələr", Font = EtoDrawing.SystemFonts.Bold() },
                _rangeDropDown,
                _customRangeBox,

                new StackLayout
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
                    VerticalContentAlignment = VerticalAlignment.Center,
                    Items =
                    {
                        new Label { Text = "Nüsxə sayı:" },
                        _copiesStepper
                    }
                },

                new Label { Text = "İstiqamət", Font = EtoDrawing.SystemFonts.Bold() },
                _orientationDropDown,
                _autoRotateCheck,

                new Label { Text = "Vərəq ölçüsü", Font = EtoDrawing.SystemFonts.Bold() },
                _paperSizeDropDown,

                new Label { Text = "Rəng", Font = EtoDrawing.SystemFonts.Bold() },
                _colorDropDown,

                new Label { Text = "Kənar boşluqlar (Margin)", Font = EtoDrawing.SystemFonts.Bold() },
                _marginPresetDropDown,
                _customMarginsPanel,

                new Label { Text = "Miqyas", Font = EtoDrawing.SystemFonts.Bold() },
                _scaleModeDropDown,
                _customScalePanel,

                new Label { Text = "Vərəqdə yerləşmə", Font = EtoDrawing.SystemFonts.Bold() },
                placementGrid
            }
        };

        var printButton = new Button { Text = "Çap et", Width = 100 };
        var cancelButton = new Button { Text = "Ləğv et", Width = 90 };
        DefaultButton = printButton;
        AbortButton = cancelButton;

        printButton.Click += (_, _) =>
        {
            SyncSettingsFromControls();
            if (_previewPages.Count == 0)
            {
                MessageBox.Show(this, "Çap üçün səhifə tapılmadı. Səhifə aralığını yoxlayın.", MessageBoxType.Warning);
                return;
            }
            _lastSettings = ResultSettings.Clone();
            Close(true);
        };
        cancelButton.Click += (_, _) => Close(false);

        var footer = new StackLayout
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Padding = new EtoDrawing.Padding(12, 10),
            Items = { new StackLayoutItem(null, true), cancelButton, printButton }
        };

        var rightPane = new TableLayout
        {
            Width = 340,
            Rows =
            {
                new TableRow(new TableCell(new Scrollable { Content = settingsContent, Border = BorderType.None }, true))
                {
                    ScaleHeight = true
                },
                new TableRow(footer)
            }
        };

        Content = new TableLayout
        {
            Rows =
            {
                new TableRow(new TableCell(leftPane, true), rightPane) { ScaleHeight = true }
            }
        };
    }

    private void LoadInitialState()
    {
        RefreshPaperSizesForPrinter(ResultSettings.PrinterName);

        _rangeDropDown.SelectedKey = ResultSettings.RangeOption.ToString();
        _customRangeBox.Text = ResultSettings.CustomPageRange;
        _customRangeBox.Visible = ResultSettings.RangeOption == PageRangeOption.Custom;

        _copiesStepper.Value = Math.Clamp(ResultSettings.Copies, 1, 999);
        _orientationDropDown.SelectedKey = ResultSettings.Landscape ? "landscape" : "portrait";
        _autoRotateCheck.Checked = ResultSettings.AutoRotate;
        _colorDropDown.SelectedKey = ResultSettings.Grayscale ? "gray" : "color";

        _marginPresetDropDown.SelectedKey = ResultSettings.MarginPreset.ToString();
        _marginTop.Value = ResultSettings.MarginTopMm;
        _marginRight.Value = ResultSettings.MarginRightMm;
        _marginBottom.Value = ResultSettings.MarginBottomMm;
        _marginLeft.Value = ResultSettings.MarginLeftMm;
        _customMarginsPanel.Visible = ResultSettings.MarginPreset == CustomMarginPreset.Custom;

        _scaleModeDropDown.SelectedKey = ResultSettings.ScaleMode.ToString();
        _scalePercentStepper.Value = Math.Clamp(ResultSettings.CustomScalePercent, 10, 400);
        _customScalePanel.Visible = ResultSettings.ScaleMode == CustomScaleMode.Custom;

        UpdatePlacementButtons();
    }

    private void RefreshPaperSizesForPrinter(string printerName)
    {
        _availablePaperSizes.Clear();
        _paperSizeDropDown.Items.Clear();

        try
        {
            _probeDocument.PrinterSettings.PrinterName = printerName;
            foreach (PaperSize ps in _probeDocument.PrinterSettings.PaperSizes)
            {
                if (_availablePaperSizes.All(x => x.PaperName != ps.PaperName))
                {
                    _availablePaperSizes.Add(ps);
                    _paperSizeDropDown.Items.Add(ps.PaperName, ps.PaperName);
                }
            }
        }
        catch
        {
            // Fallback if printer driver fails to enumerate paper sizes
        }

        if (_availablePaperSizes.Count == 0)
        {
            var fallbackA4 = new PaperSize("A4", 827, 1169);
            var fallbackLetter = new PaperSize("Letter", 850, 1100);
            _availablePaperSizes.Add(fallbackA4);
            _availablePaperSizes.Add(fallbackLetter);
            _paperSizeDropDown.Items.Add(fallbackA4.PaperName, fallbackA4.PaperName);
            _paperSizeDropDown.Items.Add(fallbackLetter.PaperName, fallbackLetter.PaperName);
        }

        var match = _availablePaperSizes.FirstOrDefault(p =>
            string.Equals(p.PaperName, ResultSettings.PaperSizeName, StringComparison.OrdinalIgnoreCase))
            ?? _availablePaperSizes.FirstOrDefault(p => p.Kind == PaperKind.A4)
            ?? _availablePaperSizes[0];

        _paperSizeDropDown.SelectedKey = match.PaperName;
        ResultSettings.PaperSizeName = match.PaperName;
    }

    private void WireEvents()
    {
        _printerDropDown.SelectedKeyChanged += (_, _) =>
        {
            if (_suppressUpdates) return;
            ResultSettings.PrinterName = _printerDropDown.SelectedKey;
            RefreshPaperSizesForPrinter(ResultSettings.PrinterName);
            RenderPreview();
        };

        _rangeDropDown.SelectedKeyChanged += (_, _) =>
        {
            if (_suppressUpdates) return;
            _customRangeBox.Visible = _rangeDropDown.SelectedKey == nameof(PageRangeOption.Custom);
            SyncSettingsFromControls();
            RebuildPreviewList();
            RenderPreview();
        };

        _customRangeBox.TextChanged += (_, _) =>
        {
            if (_suppressUpdates) return;
            SyncSettingsFromControls();
            RebuildPreviewList();
            RenderPreview();
        };

        _orientationDropDown.SelectedKeyChanged += (_, _) => OnSettingChanged();
        _autoRotateCheck.CheckedChanged += (_, _) => OnSettingChanged();
        _paperSizeDropDown.SelectedKeyChanged += (_, _) => OnSettingChanged();
        _colorDropDown.SelectedKeyChanged += (_, _) => OnSettingChanged();

        _marginPresetDropDown.SelectedKeyChanged += (_, _) =>
        {
            if (_suppressUpdates) return;
            if (Enum.TryParse<CustomMarginPreset>(_marginPresetDropDown.SelectedKey, out var preset))
            {
                ResultSettings.MarginPreset = preset;
                _customMarginsPanel.Visible = preset == CustomMarginPreset.Custom;
                if (preset != CustomMarginPreset.Custom)
                {
                    ResultSettings.ApplyMarginPreset();
                    _suppressUpdates = true;
                    _marginTop.Value = ResultSettings.MarginTopMm;
                    _marginRight.Value = ResultSettings.MarginRightMm;
                    _marginBottom.Value = ResultSettings.MarginBottomMm;
                    _marginLeft.Value = ResultSettings.MarginLeftMm;
                    _suppressUpdates = false;
                }
            }
            RenderPreview();
        };

        _marginTop.ValueChanged += (_, _) => OnSettingChanged();
        _marginRight.ValueChanged += (_, _) => OnSettingChanged();
        _marginBottom.ValueChanged += (_, _) => OnSettingChanged();
        _marginLeft.ValueChanged += (_, _) => OnSettingChanged();

        _scaleModeDropDown.SelectedKeyChanged += (_, _) =>
        {
            if (_suppressUpdates) return;
            _customScalePanel.Visible = _scaleModeDropDown.SelectedKey == nameof(CustomScaleMode.Custom);
            OnSettingChanged();
        };
        _scalePercentStepper.ValueChanged += (_, _) => OnSettingChanged();

        _prevPageButton.Click += (_, _) =>
        {
            if (_currentPreviewIndex > 0)
            {
                _currentPreviewIndex--;
                RenderPreview();
            }
        };
        _nextPageButton.Click += (_, _) =>
        {
            if (_currentPreviewIndex < _previewPages.Count - 1)
            {
                _currentPreviewIndex++;
                RenderPreview();
            }
        };
    }

    private void OnSettingChanged()
    {
        if (_suppressUpdates) return;
        SyncSettingsFromControls();
        RenderPreview();
    }

    private void SyncSettingsFromControls()
    {
        ResultSettings.PrinterName = _printerDropDown.SelectedKey ?? string.Empty;
        ResultSettings.Copies = (int) Math.Round(_copiesStepper.Value);
        ResultSettings.Landscape = _orientationDropDown.SelectedKey == "landscape";
        ResultSettings.AutoRotate = _autoRotateCheck.Checked == true;
        ResultSettings.PaperSizeName = _paperSizeDropDown.SelectedKey ?? "A4";
        ResultSettings.Grayscale = _colorDropDown.SelectedKey == "gray";

        if (Enum.TryParse<PageRangeOption>(_rangeDropDown.SelectedKey, out var rangeOpt))
        {
            ResultSettings.RangeOption = rangeOpt;
        }
        ResultSettings.CustomPageRange = _customRangeBox.Text?.Trim() ?? string.Empty;

        if (Enum.TryParse<CustomMarginPreset>(_marginPresetDropDown.SelectedKey, out var marginPreset))
        {
            ResultSettings.MarginPreset = marginPreset;
        }
        ResultSettings.MarginTopMm = (float) _marginTop.Value;
        ResultSettings.MarginRightMm = (float) _marginRight.Value;
        ResultSettings.MarginBottomMm = (float) _marginBottom.Value;
        ResultSettings.MarginLeftMm = (float) _marginLeft.Value;

        if (Enum.TryParse<CustomScaleMode>(_scaleModeDropDown.SelectedKey, out var scaleMode))
        {
            ResultSettings.ScaleMode = scaleMode;
        }
        ResultSettings.CustomScalePercent = (float) _scalePercentStepper.Value;
    }

    private void UpdatePlacementButtons()
    {
        for (int r = 0; r < 3; r++)
        {
            for (int c = 0; c < 3; c++)
            {
                var btn = _placementButtons[r, c];
                bool active = btn.Tag is PagePlacement p && p == ResultSettings.Placement;
                btn.BackgroundColor = active
                    ? EtoDrawing.Color.FromArgb(0x1A, 0x73, 0xE8)
                    : EtoDrawing.Colors.Transparent;
                btn.TextColor = active ? EtoDrawing.Colors.White : EtoDrawing.SystemColors.ControlText;
            }
        }
    }

    private void RebuildPreviewList()
    {
        _previewPages = PrintDocumentPrinter.ResolvePages(_allImages, _selectedImages, ResultSettings);
        if (_currentPreviewIndex >= _previewPages.Count)
        {
            _currentPreviewIndex = Math.Max(0, _previewPages.Count - 1);
        }
    }

    private void RenderPreview()
    {
        _pageCounterLabel.Text = _previewPages.Count == 0
            ? "0 / 0"
            : $"{_currentPreviewIndex + 1} / {_previewPages.Count}";
        _prevPageButton.Enabled = _currentPreviewIndex > 0;
        _nextPageButton.Enabled = _currentPreviewIndex < _previewPages.Count - 1;

        if (_previewPages.Count == 0)
        {
            _previewImageView.Image?.Dispose();
            _previewImageView.Image = null;
            _paperInfoLabel.Text = string.Empty;
            return;
        }

        var paper = _availablePaperSizes.FirstOrDefault(p => p.PaperName == ResultSettings.PaperSizeName)
                    ?? new PaperSize("A4", 827, 1169);

        // Dimensions in hundredths of an inch (same unit as PrintPageEventArgs.PageBounds)
        float paperW = ResultSettings.Landscape ? Math.Max(paper.Width, paper.Height) : Math.Min(paper.Width, paper.Height);
        float paperH = ResultSettings.Landscape ? Math.Min(paper.Width, paper.Height) : Math.Max(paper.Width, paper.Height);

        _paperInfoLabel.Text = $"{paper.PaperName} ({paperW * 0.254f:0} × {paperH * 0.254f:0} mm)";

        const int maxPreviewDim = 900;
        float previewScale = maxPreviewDim / Math.Max(paperW, paperH);
        int bmpW = Math.Max(1, (int) Math.Round(paperW * previewScale));
        int bmpH = Math.Max(1, (int) Math.Round(paperH * previewScale));

        using var canvas = new Gdi.Bitmap(bmpW, bmpH);
        using (var g = Gdi.Graphics.FromImage(canvas))
        {
            g.Clear(Gdi.Color.White);
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;

            // Scale Graphics coordinate system so DrawPage operates in exact hundredths of an inch
            g.ScaleTransform(previewScale, previewScale);

            var pageBounds = new Gdi.RectangleF(0, 0, paperW, paperH);
            using var rendered = _previewPages[_currentPreviewIndex].Render();
            PrintDocumentPrinter.DrawPage(g, rendered, pageBounds, ResultSettings, drawMarginGuides: true);
        }

        using var ms = new MemoryStream();
        canvas.Save(ms, ImageFormat.Png);
        ms.Position = 0;

        var oldImage = _previewImageView.Image;
        _previewImageView.Image = new EtoDrawing.Bitmap(ms);
        oldImage?.Dispose();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _previewImageView.Image?.Dispose();
            _probeDocument.Dispose();
        }
        base.Dispose(disposing);
    }
}