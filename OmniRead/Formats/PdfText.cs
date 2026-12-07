using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;

using OmniRead.Models;

using UglyToad.PdfPig.Content;

using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

using PigDocument = UglyToad.PdfPig.PdfDocument;
using WinPdfDocument = Windows.Data.Pdf.PdfDocument;
using WinPdfPage = Windows.Data.Pdf.PdfPage;

namespace OmniRead.Formats;

/// <summary>
/// The text of PDF pages, with the place of every word on the page. Text the PDF carries is read from the file
/// itself; a page without any (a scan) is read by the text recognition that comes with Windows. Nothing leaves
/// the computer either way.
/// </summary>
internal sealed class PdfText(string path, WinPdfDocument rendered) : IDisposable {
    /// <summary>A page with fewer letters than this is taken for a scan and read by recognition.</summary>
    private const int FewestLetters = 12;
    private const uint OcrWidth = 1600;

    private readonly Lock _gate = new();
    private PigDocument? _document;
    private bool _unreadable;
    private OcrEngine? _ocr;
    private bool _ocrTried;

    /// <summary>The text of one page, counted from 0; null when the page has none that can be found.</summary>
    public async Task<PageText?> ReadAsync(int pageIndex) {
        PageText? embedded = await Task.Run(() => ReadEmbedded(pageIndex));
        if ((embedded is not null) && (embedded.Text.Count(char.IsLetterOrDigit) >= FewestLetters)) {
            return embedded;
        }
        return await RecognizeAsync(pageIndex) ?? embedded;
    }

    private PageText? ReadEmbedded(int pageIndex) {
        lock (_gate) {
            if (_unreadable) {
                return null;
            }
            try {
                _document ??= PigDocument.Open(path);
                if (pageIndex >= _document.NumberOfPages) {
                    return null;
                }
                Page page = _document.GetPage(pageIndex + 1);
                double width = page.Width;
                double height = page.Height;
                if ((width <= 0) || (height <= 0)) {
                    return null;
                }
                List<(string Text, double X, double Y, double Width, double Height)> words = [];
                foreach (Word word in page.GetWords()) {
                    string text = word.Text.Trim();
                    if (text.Length == 0) {
                        continue;
                    }
                    // PDF pages are measured from the bottom left; the reader counts from the top.
                    words.Add((
                        text,
                        word.BoundingBox.Left / width,
                        1 - (word.BoundingBox.Top / height),
                        word.BoundingBox.Width / width,
                        word.BoundingBox.Height / height));
                }
                return Build(words, width / height);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) {
                // A damaged or protected file has no text to offer; one bad page does not rule out the others.
                if (_document is null) {
                    _unreadable = true;
                }
                return null;
            }
        }
    }

    /// <summary>Reads a page that is a picture of text.</summary>
    private async Task<PageText?> RecognizeAsync(int pageIndex) {
        if (!_ocrTried) {
            _ocrTried = true;
            try {
                _ocr = OcrEngine.TryCreateFromUserProfileLanguages();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) {
                _ocr = null;
            }
        }
        if (_ocr is null) {
            return null;
        }
        try {
            using WinPdfPage page = rendered.GetPage((uint)pageIndex);
            double aspect = page.Size.Width / page.Size.Height;
            // The picture must fit the recogniser, which has a largest size it will take.
            uint limit = OcrEngine.MaxImageDimension;
            uint width = (uint)Math.Min(OcrWidth, Math.Min(limit, limit * aspect));
            using InMemoryRandomAccessStream stream = new();
            await page.RenderToStreamAsync(stream, new Windows.Data.Pdf.PdfPageRenderOptions { DestinationWidth = width });
            BitmapDecoder decoder = await BitmapDecoder.CreateAsync(stream);
            using SoftwareBitmap bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
            OcrResult result = await _ocr.RecognizeAsync(bitmap);
            double pixelWidth = bitmap.PixelWidth;
            double pixelHeight = bitmap.PixelHeight;
            List<(string Text, double X, double Y, double Width, double Height)> words = [];
            foreach (OcrLine line in result.Lines) {
                foreach (OcrWord word in line.Words) {
                    words.Add((
                        word.Text,
                        word.BoundingRect.X / pixelWidth,
                        word.BoundingRect.Y / pixelHeight,
                        word.BoundingRect.Width / pixelWidth,
                        word.BoundingRect.Height / pixelHeight));
                }
            }
            return Build(words, aspect);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) {
            return null;
        }
    }

    /// <summary>Joins the words with single spaces, and notes where in that text each one is.</summary>
    internal static PageText? Build(List<(string Text, double X, double Y, double Width, double Height)> words, double aspect) {
        if (words.Count == 0) {
            return null;
        }
        StringBuilder text = new();
        List<PageWord> placed = [];
        foreach ((string word, double x, double y, double width, double height) in words) {
            if (text.Length > 0) {
                text.Append(' ');
            }
            placed.Add(new PageWord(text.Length, word.Length, x, y, width, height));
            text.Append(word);
        }
        return new PageText(text.ToString(), placed, aspect);
    }

    public void Dispose() {
        lock (_gate) {
            _document?.Dispose();
            _document = null;
            _unreadable = true;
        }
    }
}