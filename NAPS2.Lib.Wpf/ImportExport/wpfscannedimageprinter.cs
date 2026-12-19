namespace NAPS2.ImportExport;

/// <summary>
/// Delegates Windows printing to PrintDocumentPrinter so Ctrl+P opens the custom
/// Chrome-style Print Preview & Settings dialog instead of the limited Windows Print Dialog.
/// </summary>
public class WpfScannedImagePrinter : IScannedImagePrinter
{
    private readonly PrintDocumentPrinter _customPrinter = new();

    public Task<bool> PromptToPrint(
        Eto.Forms.Window parentWindow, IList<ProcessedImage> images, IList<ProcessedImage> selectedImages)
    {
        return _customPrinter.PromptToPrint(parentWindow, images, selectedImages);
    }
}