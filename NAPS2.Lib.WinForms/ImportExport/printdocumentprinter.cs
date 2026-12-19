using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Printing;
using NAPS2.Images.Gdi;

namespace NAPS2.ImportExport;

public class PrintDocumentPrinter : IScannedImagePrinter
{
    public async Task<bool> PromptToPrint(
        Eto.Forms.Window parentWindow, IList<ProcessedImage> images, IList<ProcessedImage> selectedImages)
    {
        if (!images.Any())
        {
            return false;
        }

        using var dialog = new CustomPrintForm(images, selectedImages);
        if (dialog.ShowModal(parentWindow))
        {
            return await Print(dialog.ResultSettings, images, selectedImages);
        }
        return false;
    }

    public async Task<bool> Print(
        CustomPrintSettings settings, IList<ProcessedImage> images, IList<ProcessedImage> selectedImages)
    {
        var imagesToPrint = ResolvePages(images, selectedImages, settings);
        if (imagesToPrint.Count == 0)
        {
            return false;
        }

        return await Task.Run(() =>
        {
            using var printDocument = new PrintDocument();
            if (!string.IsNullOrEmpty(settings.PrinterName))
            {
                printDocument.PrinterSettings.PrinterName = settings.PrinterName;
            }
            printDocument.PrinterSettings.Copies = (short) Math.Clamp(settings.Copies, 1, short.MaxValue);
            printDocument.DefaultPageSettings.Landscape = settings.Landscape;
            printDocument.DefaultPageSettings.Color = !settings.Grayscale;
            printDocument.DefaultPageSettings.Margins = new Margins(0, 0, 0, 0);

            // Apply selected paper size from the printer
            foreach (PaperSize ps in printDocument.PrinterSettings.PaperSizes)
            {
                if (string.Equals(ps.PaperName, settings.PaperSizeName, StringComparison.OrdinalIgnoreCase))
                {
                    printDocument.DefaultPageSettings.PaperSize = ps;
                    break;
                }
            }

            int i = 0;
            printDocument.PrintPage += (_, e) =>
            {
                if (e.Graphics == null) return;

                using var rendered = imagesToPrint[i].Render();
                var pageBounds = new RectangleF(0, 0, e.PageBounds.Width, e.PageBounds.Height);
                DrawPage(e.Graphics, rendered, pageBounds, settings, drawMarginGuides: false);

                e.HasMorePages = ++i < imagesToPrint.Count;
            };

            printDocument.Print();

            Log.Event(EventType.Print, new EventParams
            {
                Name = UiStrings.Print,
                Pages = imagesToPrint.Count,
                DeviceName = printDocument.PrinterSettings.PrinterName
            });

            return true;
        });
    }

    public static List<ProcessedImage> ResolvePages(
        IList<ProcessedImage> images, IList<ProcessedImage> selectedImages, CustomPrintSettings settings)
    {
        return settings.RangeOption switch
        {
            PageRangeOption.All => images.ToList(),
            PageRangeOption.Selected => selectedImages.ToList(),
            PageRangeOption.Custom => ParseCustomRange(settings.CustomPageRange, images),
            _ => images.ToList()
        };
    }

    private static List<ProcessedImage> ParseCustomRange(string rangeText, IList<ProcessedImage> images)
    {
        var result = new List<ProcessedImage>();
        if (string.IsNullOrWhiteSpace(rangeText) || images.Count == 0)
        {
            return result;
        }

        var parts = rangeText.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var part in parts)
        {
            if (part.Contains('-'))
            {
                var bounds = part.Split('-', StringSplitOptions.TrimEntries);
                if (bounds.Length == 2 &&
                    int.TryParse(bounds[0], out int start) &&
                    int.TryParse(bounds[1], out int end))
                {
                    start = Math.Max(1, start);
                    end = Math.Min(images.Count, end);
                    for (int p = start; p <= end; p++)
                    {
                        result.Add(images[p - 1]);
                    }
                }
            }
            else if (int.TryParse(part, out int single) && single >= 1 && single <= images.Count)
            {
                result.Add(images[single - 1]);
            }
        }
        return result;
    }

    /// <summary>
    /// Shared GDI+ rendering routine used by both live preview and actual printing.
    /// Coordinate unit: hundredths of an inch (1 mm = 100 / 25.4f units).
    /// </summary>
    public static void DrawPage(
        Graphics graphics,
        IMemoryImage sourceImage,
        RectangleF pageBounds,
        CustomPrintSettings settings,
        bool drawMarginGuides)
    {
        const float mmToHundredthsInch = 100f / 25.4f;

        float mLeft = settings.MarginLeftMm * mmToHundredthsInch;
        float mTop = settings.MarginTopMm * mmToHundredthsInch;
        float mRight = settings.MarginRightMm * mmToHundredthsInch;
        float mBottom = settings.MarginBottomMm * mmToHundredthsInch;

        var contentRect = new RectangleF(
            pageBounds.Left + mLeft,
            pageBounds.Top + mTop,
            Math.Max(1f, pageBounds.Width - mLeft - mRight),
            Math.Max(1f, pageBounds.Height - mTop - mBottom));

        IMemoryImage workingImage = sourceImage;
        bool rotated = false;
        try
        {
            if (settings.AutoRotate &&
                Math.Sign(workingImage.Width - workingImage.Height) !=
                Math.Sign(contentRect.Width - contentRect.Height))
            {
                workingImage = workingImage.PerformTransform(new RotationTransform(90));
                rotated = true;
            }

            using var bmp = workingImage.AsBitmap();
            float imgW = bmp.Width;
            float imgH = bmp.Height;
            float targetW;
            float targetH;

            switch (settings.ScaleMode)
            {
                case CustomScaleMode.FillPage:
                    float fillScale = Math.Max(contentRect.Width / imgW, contentRect.Height / imgH);
                    targetW = imgW * fillScale;
                    targetH = imgH * fillScale;
                    break;

                case CustomScaleMode.ActualSize:
                    float dpiX = bmp.HorizontalResolution > 0 ? bmp.HorizontalResolution : 96f;
                    float dpiY = bmp.VerticalResolution > 0 ? bmp.VerticalResolution : 96f;
                    targetW = imgW / dpiX * 100f;
                    targetH = imgH / dpiY * 100f;
                    break;

                case CustomScaleMode.Custom:
                    float customFactor = Math.Clamp(settings.CustomScalePercent, 10f, 400f) / 100f;
                    float baseFit = Math.Min(contentRect.Width / imgW, contentRect.Height / imgH);
                    targetW = imgW * baseFit * customFactor;
                    targetH = imgH * baseFit * customFactor;
                    break;

                case CustomScaleMode.FitToPage:
                default:
                    float fitScale = Math.Min(contentRect.Width / imgW, contentRect.Height / imgH);
                    targetW = imgW * fitScale;
                    targetH = imgH * fitScale;
                    break;
            }

            float targetX = settings.Placement switch
            {
                PagePlacement.TopLeft or PagePlacement.MiddleLeft or PagePlacement.BottomLeft
                    => contentRect.Left,
                PagePlacement.TopRight or PagePlacement.MiddleRight or PagePlacement.BottomRight
                    => contentRect.Right - targetW,
                _ => contentRect.Left + (contentRect.Width - targetW) / 2f
            };

            float targetY = settings.Placement switch
            {
                PagePlacement.TopLeft or PagePlacement.TopCenter or PagePlacement.TopRight
                    => contentRect.Top,
                PagePlacement.BottomLeft or PagePlacement.BottomCenter or PagePlacement.BottomRight
                    => contentRect.Bottom - targetH,
                _ => contentRect.Top + (contentRect.Height - targetH) / 2f
            };

            var destRect = new RectangleF(targetX, targetY, targetW, targetH);

            var prevState = graphics.Save();
            graphics.SetClip(contentRect);
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;

            if (settings.Grayscale)
            {
                using var attrs = new ImageAttributes();
                attrs.SetColorMatrix(new ColorMatrix(
                [
                    [0.299f, 0.299f, 0.299f, 0f, 0f],
                    [0.587f, 0.587f, 0.587f, 0f, 0f],
                    [0.114f, 0.114f, 0.114f, 0f, 0f],
                    [0f,     0f,     0f,     1f, 0f],
                    [0f,     0f,     0f,     0f, 1f]
                ]));
                graphics.DrawImage(
                    bmp,
                    Rectangle.Round(destRect),
                    0, 0, bmp.Width, bmp.Height,
                    GraphicsUnit.Pixel,
                    attrs);
            }
            else
            {
                graphics.DrawImage(bmp, destRect);
            }

            graphics.Restore(prevState);

            if (drawMarginGuides && (mLeft > 0 || mTop > 0 || mRight > 0 || mBottom > 0))
            {
                using var pen = new Pen(Color.FromArgb(140, 26, 115, 232), 1.5f)
                {
                    DashStyle = DashStyle.Dash
                };
                graphics.DrawRectangle(pen, contentRect.X, contentRect.Y, contentRect.Width, contentRect.Height);
            }
        }
        finally
        {
            if (rotated)
            {
                workingImage.Dispose();
            }
        }
    }
}