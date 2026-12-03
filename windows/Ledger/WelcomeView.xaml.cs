using Microsoft.UI.Xaml.Controls;

namespace Ledger;

/// First run (wireframe 13): shown when there is no last file to reopen.
public sealed partial class WelcomeView : UserControl
{
    public WelcomeView(string? note, Action import, Action create, Action open)
    {
        InitializeComponent();
        Note.Message = note ?? "";
        Note.IsOpen = note is not null;
        ImportButton.Click += (_, _) => import();
        CreateButton.Click += (_, _) => create();
        OpenButton.Click += (_, _) => open();
    }
}
