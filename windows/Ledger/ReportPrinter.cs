using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Printing;
using Windows.Foundation;
using Windows.Graphics.Printing;

namespace Ledger;

/// Prints through the standard Windows print dialog (its preview, printer choice and Microsoft Print to PDF), portrait.
/// The pages are made again whenever the dialog's paper size changes.
static class ReportPrinter
{
    /// The job being printed: the dialog asks it for pages after ShowPrintUIForWindowAsync returns, so it must outlive the call.
    static PrintDocument? Current { get; set; }

    /// `pages` makes the printed pages for a sheet of paper, in 1/96 inch.
    internal static async void Print(Window window, XamlRoot root, string title, Func<Size, List<UIElement>> pages)
    {
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
        var document = new PrintDocument();
        var source = document.DocumentSource;
        List<UIElement> made = [];
        document.Paginate += (_, e) =>
        {
            made = pages(e.PrintTaskOptions.GetPageDescription(0).PageSize);
            document.SetPreviewPageCount(made.Count, PreviewPageCountType.Final);
        };
        document.GetPreviewPage += (_, e) => document.SetPreviewPage(e.PageNumber, made[e.PageNumber - 1]);
        document.AddPages += (_, _) =>
        {
            foreach (var page in made) document.AddPage(page);
            document.AddPagesComplete();
        };
        Current = document;

        void Requested(PrintManager sender, PrintTaskRequestedEventArgs e)
        {
            var task = e.Request.CreatePrintTask(title, r => r.SetSource(source));
            task.Options.Orientation = PrintOrientation.Portrait;
        }
        var manager = PrintManagerInterop.GetForWindow(hwnd);
        manager.PrintTaskRequested += Requested;
        try { await PrintManagerInterop.ShowPrintUIForWindowAsync(hwnd); }
        catch (Exception e) { await Dialogs.Message(root, "Couldn't print", e.Message); }
        finally { manager.PrintTaskRequested -= Requested; }
    }
}
