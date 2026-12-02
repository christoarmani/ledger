using LedgerKit;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using uniffi.ledger_core;

namespace Ledger;

/// Wireframe 5, like ReconcileStartSheet in mac/Ledger/Reconcile.swift: statement details, or Update Balance (a quick
/// adjustment with no ticking). After Continue the session is started and `Started` is true.
/// With a `session`, it changes the details of that open reconcile instead.
sealed partial class ReconcileStartDialog : Dialog
{
    readonly LedgerFile _file;
    readonly Names _names;
    readonly long _accountId;
    readonly string _accountName;
    readonly bool _editing;
    readonly string? _suggested;
    bool _updatingBalance;

    readonly TextBox _date = new() { Header = "Ending statement date" };
    readonly TextBox _prior = new() { Header = "Prior balance" };
    readonly TextBox _ending = new() { Header = "Ending balance" };
    readonly TextBox _scAmount = Small("Amount"), _scDate = Small("Date"), _intAmount = Small("Amount"), _intDate = Small("Date");
    readonly AutoSuggestBox _scCategory = Category(), _intCategory = Category();
    readonly StackPanel _optional = new() { Spacing = 12 };
    readonly TextBlock _error = new() { Foreground = (Brush)Application.Current.Resources["SystemFillColorCriticalBrush"], TextWrapping = TextWrapping.Wrap };

    internal bool Started { get; private set; }

    internal ReconcileStartDialog(XamlRoot root, LedgerFile file, Names names, long accountId, string accountName, long priorCents, ReconcileSession? session = null)
    {
        XamlRoot = root;
        _file = file;
        _names = names;
        _accountId = accountId;
        _accountName = accountName;
        _editing = session is not null;
        Title = _editing ? $"Statement Details: {accountName}" : $"Reconcile: {accountName}";
        PrimaryButtonText = _editing ? "Save" : "Continue";
        SecondaryButtonText = _editing ? "" : "Update Balance…";
        CloseButtonText = "Cancel";
        DefaultButton = ContentDialogButton.Primary;

        if (session is null) _date.Text = _suggested = Format.Date(file.SuggestedStatementDate(accountId, Format.Iso(DateOnly.FromDateTime(DateTime.Today))));
        // Prior balance comes from the last reconcile: the sum of reconciled entries.
        _prior.Text = Format.Money(priorCents);
        // The categories from last time. With no amount they are ignored.
        var last = file.StatementCategories(accountId);
        if (session?.Interest is null) _intCategory.Text = names.Of(last.Interest, null);
        if (session?.ServiceCharge is null) _scCategory.Text = names.Of(last.ServiceCharge, null);
        if (session is { } s)
        {
            _date.Text = Format.Date(s.StatementDate);
            _ending.Text = Format.Money(s.EndingBalanceCents);
            Fill(s.Interest, s.StatementDate, _intAmount, _intDate, _intCategory);
            Fill(s.ServiceCharge, s.StatementDate, _scAmount, _scDate, _scCategory);
        }
        foreach (var b in new[] { _scCategory, _intCategory })
        {
            b.TextChanged += (box, e) => { if (e.Reason == AutoSuggestionBoxTextChangeReason.UserInput) box.ItemsSource = _names.Suggest(box.Text, _accountId); };
            CategoryArrow.Add(b, () => _names.All(transfers: false)); // these lines can't be transfers
        }

        _optional.Children.Add(Row("Interest earned (optional)", _intAmount, _intDate, _intCategory));
        _optional.Children.Add(Row("Service charge (optional)", _scAmount, _scDate, _scCategory));
        // A blank date means the statement date, so that is what the empty boxes show.
        void ShowStatementDate() => _scDate.PlaceholderText = _intDate.PlaceholderText = _date.Text;
        ShowStatementDate();
        _date.TextChanged += (_, _) => ShowStatementDate();
        var balances = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition() } };
        Grid.SetColumn(_ending, 1);
        balances.Children.Add(_prior);
        balances.Children.Add(_ending);
        // The error line takes no room until there is one.
        _error.Visibility = Visibility.Collapsed;
        _error.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) => _error.Visibility = _error.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed);
        var panel = new StackPanel { Spacing = 12, Width = 440 };
        foreach (var e in new UIElement[] { _date, balances, _optional, _error }) panel.Children.Add(e);
        Content = panel;

        PrimaryButtonClick += Primary;
        SecondaryButtonClick += (_, args) => { args.Cancel = true; UpdateBalanceMode(); };
        Opened += (_, _) => _ending.Focus(FocusState.Keyboard);
    }

    /// A line on the statement date keeps its date blank, so it follows a corrected statement date.
    void Fill(StatementLine? line, string statementDate, TextBox amount, TextBox date, AutoSuggestBox category)
    {
        if (line is null) return;
        amount.Text = Format.Money(line.AmountCents);
        if (line.Date != statementDate) date.Text = Format.Date(line.Date);
        category.Text = _names.Of(line.CategoryId, null);
    }

    static TextBox Small(string placeholder) => new() { PlaceholderText = placeholder };
    static AutoSuggestBox Category() => new() { PlaceholderText = "Category", UpdateTextOnSelect = true };

    /// The label is above its three boxes.
    static StackPanel Row(string label, TextBox amount, TextBox date, AutoSuggestBox category)
    {
        var g = new Grid { ColumnSpacing = 8 };
        foreach (var w in new[] { 104d, 112 }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(date, 1);
        Grid.SetColumn(category, 2);
        foreach (var e in new FrameworkElement[] { amount, date, category }) g.Children.Add(e);
        return new StackPanel { Spacing = 8, Children = { new TextBlock { Text = label }, g } };
    }

    void UpdateBalanceMode()
    {
        _updatingBalance = true;
        Title = $"Update Balance: {_accountName}";
        PrimaryButtonText = "Update";
        SecondaryButtonText = "";
        _date.Header = "Date";
        if (_date.Text == _suggested) _date.Text = Format.Date(DateOnly.FromDateTime(DateTime.Today)); // not a statement date
        _ending.Header = "Balance";
        _prior.Visibility = _optional.Visibility = Visibility.Collapsed;
        Grid.SetColumn(_ending, 0);
        Grid.SetColumnSpan(_ending, 2);
        _error.Text = "";
        _ending.Focus(FocusState.Keyboard);
    }

    static DateOnly? ParseDate(string text) => Format.ParseDate(text, DateOnly.FromDateTime(DateTime.Today));

    void Primary(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        args.Cancel = true; // closed below only when it worked
        if (ParseDate(_date.Text) is not { } date) { _error.Text = "Enter the date as M/D/YYYY."; return; }
        if (LedgerCoreMethods.ParseMoney(_ending.Text) is not { } ending) { _error.Text = _updatingBalance ? "Enter the balance." : "Enter the ending balance."; return; }
        try
        {
            if (_updatingBalance)
            {
                _file.UpdateBalance(_accountId, Format.Iso(date), ending);
                args.Cancel = false;
                return;
            }
            long? prior = null;
            if (_prior.Text.Trim().Length > 0)
            {
                if (LedgerCoreMethods.ParseMoney(_prior.Text) is not { } p) { _error.Text = "Enter the prior balance as a number."; return; }
                prior = p;
            }
            if (!Line(_scAmount, _scDate, _scCategory, date, out var sc) || !Line(_intAmount, _intDate, _intCategory, date, out var interest)) return;
            if (_editing) _file.UpdateReconcile(_accountId, Format.Iso(date), prior, ending, sc, interest);
            else _file.StartReconcile(_accountId, Format.Iso(date), prior, ending, sc, interest);
            Started = true;
            args.Cancel = false;
        }
        catch (LedgerException e) { _error.Text = e.Message; }
    }

    /// A service charge or interest line; an empty amount means none. The date defaults to the statement date.
    bool Line(TextBox amount, TextBox date, AutoSuggestBox category, DateOnly statementDate, out StatementLine? line)
    {
        line = null;
        if (amount.Text.Trim().Length == 0) return true;
        if (LedgerCoreMethods.ParseMoney(amount.Text) is not { } cents || cents <= 0) { _error.Text = "Enter the amount as a number, like 2.50."; return false; }
        DateOnly? d = date.Text.Trim().Length == 0 ? statementDate : ParseDate(date.Text);
        if (d is null) { _error.Text = "Enter the date as M/D/YYYY."; return false; }
        if (_names.Parse(category.Text, out var problem) is not { } ids) { _error.Text = problem!; return false; }
        if (ids.Transfer is not null) { _error.Text = $"There's no category named {category.Text.Trim()}."; return false; }
        line = new StatementLine(cents, Format.Iso(d.Value), ids.Category);
        return true;
    }
}
