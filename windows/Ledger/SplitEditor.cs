using LedgerKit;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using uniffi.ledger_core;

namespace Ledger;

/// Wireframe 3, like mac/Ledger/SplitEditor.swift. Lines are typed in the entry's own direction (a payment's lines as
/// positive amounts); Done is allowed only when Remaining is 0.00. Cancel leaves the entry as it was.
sealed partial class SplitEditor : Dialog
{
    readonly Names _names;
    readonly long _accountId;
    /// −1 for a payment, +1 for a deposit.
    readonly long _sign;
    /// The entry's total as typed; null when no amount was typed (the total then follows the lines).
    readonly long? _total;
    readonly List<(AutoSuggestBox Category, TextBox Memo, TextBox Amount)> _lines = [];
    readonly StackPanel _rows = new() { Spacing = 6 };
    readonly TextBlock _totalText = new() { HorizontalAlignment = HorizontalAlignment.Right };
    readonly TextBlock _remainingText = new();
    readonly TextBlock _error = new() { Style = TextStyles.Negative, TextWrapping = TextWrapping.Wrap };

    /// The new lines (amounts signed from the account's point of view), set when Done is clicked.
    internal SplitInput[]? Lines { get; private set; }

    internal SplitEditor(XamlRoot root, Names names, long accountId, EditRow row)
    {
        XamlRoot = root;
        _names = names;
        _accountId = accountId;
        var deposit = row.DepositBox.Text.Trim();
        var typed = deposit.Length > 0 ? deposit : row.PaymentBox.Text.Trim();
        _sign = deposit.Length > 0 ? 1 : -1;
        _total = typed.Length == 0 ? null : LedgerCoreMethods.ParseMoney(typed);

        var payee = row.PayeeBox.Text.Trim();
        Title = $"Split: {(payee.Length == 0 ? "New Entry" : payee)}";
        PrimaryButtonText = "Done";
        CloseButtonText = "Cancel";
        DefaultButton = ContentDialogButton.Primary;
        Resources["ContentDialogMaxWidth"] = 760d;
        PrimaryButtonClick += Done;

        var header = Line3("Category", "Memo", "Amount");
        var content = new StackPanel { Spacing = 8, Width = 640 };
        content.Children.Add(_totalText);
        content.Children.Add(header);
        content.Children.Add(new ScrollViewer { Content = _rows, MaxHeight = 320, Padding = new Thickness(0, 0, 16, 0) });
        content.Children.Add(_error);
        content.Children.Add(_remainingText);
        Content = content;

        if (row.KeptSplits is { } kept)
            foreach (var s in kept) AddLine(_names.Of(s.CategoryId, s.TransferAccountId), s.Memo, Format.Money(s.AmountCents * _sign));
        else if (row.CategoryBox.Text.Trim().Length > 0 || _total is not null)
            AddLine(row.CategoryBox.Text.Trim(), "", _total is { } t ? Format.Money(t) : "");
        AddBlankLineIfNeeded();
        Update();
        Opened += (_, _) => _lines[0].Category.Focus(FocusState.Keyboard);
    }

    static Grid Line3(string a, string b, string c)
    {
        var g = Columns();
        foreach (var (text, col) in new[] { (a, 0), (b, 1), (c, 2) })
        {
            var t = new TextBlock { Text = text, Style = TextStyles.Secondary };
            if (col == 2) t.TextAlignment = TextAlignment.Right;
            Grid.SetColumn(t, col);
            g.Children.Add(t);
        }
        g.Margin = new Thickness(0, 0, 16, 0);
        return g;
    }

    static Grid Columns()
    {
        var g = new Grid { ColumnSpacing = 8 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
        return g;
    }

    void AddLine(string category = "", string memo = "", string amount = "")
    {
        var c = new AutoSuggestBox { Text = category, PlaceholderText = "Category", UpdateTextOnSelect = true };
        Typeahead.Add(c, q => _names.Suggest(q, _accountId), parts: true);
        var m = new TextBox { Text = memo, PlaceholderText = "Memo" };
        var a = new TextBox { Text = amount, PlaceholderText = "Amount", TextAlignment = TextAlignment.Right, InputScope = Number() };
        AutomationProperties.SetName(c, "Category");
        AutomationProperties.SetName(m, "Memo");
        AutomationProperties.SetName(a, "Amount");
        c.TextChanged += (_, _) => AddBlankLineIfNeeded();
        a.TextChanged += (_, _) => { Update(); AddBlankLineIfNeeded(); };
        var g = Columns();
        Grid.SetColumn(m, 1);
        Grid.SetColumn(a, 2);
        g.Children.Add(c);
        g.Children.Add(m);
        g.Children.Add(a);
        _rows.Children.Add(g);
        _lines.Add((c, m, a));
    }

    static InputScope Number()
    {
        var s = new InputScope();
        s.Names.Add(new InputScopeName(InputScopeNameValue.Number));
        return s;
    }

    /// There's always one empty line at the end to type into.
    void AddBlankLineIfNeeded()
    {
        if (_lines.Count == 0 || _lines[^1].Category.Text.Length > 0 || _lines[^1].Amount.Text.Length > 0) AddLine();
    }

    /// The lines' sum, or null while an amount isn't a number.
    long? Sum()
    {
        long sum = 0;
        foreach (var l in _lines)
        {
            if (l.Amount.Text.Trim().Length == 0) continue;
            if (LedgerCoreMethods.ParseMoney(l.Amount.Text) is not { } v) return null;
            sum += v;
        }
        return sum;
    }

    void Update()
    {
        var sum = Sum();
        long? remaining = sum is { } s ? (_total ?? s) - s : null;
        _totalText.Text = $"Total {Format.Money(_total ?? sum ?? 0)}";
        _remainingText.Text = $"Remaining {(remaining is { } r ? Format.Money(r) : "—")}";
        _remainingText.Style = remaining == 0 ? TextStyles.Secondary : TextStyles.Negative;
        IsPrimaryButtonEnabled = remaining == 0;
    }

    void Done(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        var lines = new List<SplitInput>();
        foreach (var l in _lines)
        {
            if (l.Category.Text.Trim().Length == 0 && l.Amount.Text.Trim().Length == 0 && l.Memo.Text.Length == 0) continue;
            if (_names.Parse(l.Category.Text, out var problem) is not { } ids) { _error.Text = problem!; args.Cancel = true; return; }
            var cents = l.Amount.Text.Trim().Length == 0 ? 0 : LedgerCoreMethods.ParseMoney(l.Amount.Text) ?? 0;
            lines.Add(new SplitInput(ids.Category, ids.Transfer, cents * _sign, l.Memo.Text));
        }
        if (lines.Count == 0) { _error.Text = "Add at least one line."; args.Cancel = true; return; }
        Lines = [.. lines];
    }
}

/// Wireframe 4, like the Mac's TransferMoneySheet, but From is always the account on screen. To starts as the
/// account last used from there (kept in the .ldg file).
sealed partial class TransferMoneyDialog : Dialog
{
    readonly LedgerFile _file;
    readonly Account _from;
    /// The open accounts other than From, in the order To lists them.
    readonly Account[] _others;
    /// The setting that holds the last To account's id.
    readonly string _key;
    readonly ComboBox _to = new() { Header = "To", HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly TextBox _amount = new() { Header = "Amount", PlaceholderText = "0.00" };
    readonly TextBox _date = new() { Header = "Date" };
    readonly TextBox _memo = new() { Header = "Memo" };
    readonly TextBlock _error = new() { Style = TextStyles.Negative, TextWrapping = TextWrapping.Wrap };

    /// The new entry's id in the From account, set after a transfer.
    internal long? Made { get; private set; }

    internal TransferMoneyDialog(XamlRoot root, LedgerFile file, long fromAccount)
    {
        XamlRoot = root;
        _file = file;
        Title = "Transfer Money";
        PrimaryButtonText = "Transfer";
        CloseButtonText = "Cancel";
        DefaultButton = ContentDialogButton.Primary;

        var accounts = file.Accounts();
        _from = accounts.First(a => a.Id == fromAccount);
        _others = accounts.Where(a => !a.Closed && a.Id != fromAccount).ToArray();
        _key = $"transfer.to.{fromAccount}";
        var last = file.Setting(_key);
        _to.ItemsSource = _others.Select(a => a.Name).ToList();
        // The last one may have been closed or deleted since; then it's the first in the list, as before any transfer.
        _to.SelectedIndex = Math.Max(_others.Length > 0 ? 0 : -1, Array.FindIndex(_others, a => a.Id.ToString() == last));
        _date.Text = Format.Date(DateOnly.FromDateTime(DateTime.Today));

        var panel = new StackPanel { Spacing = 12, Width = 360 };
        var from = new StackPanel { Spacing = 4 };
        from.Children.Add(new TextBlock { Text = "From" });
        from.Children.Add(new TextBlock { Text = _from.Name, Style = TextStyles.Secondary, TextWrapping = TextWrapping.Wrap });
        foreach (var e in new FrameworkElement[] { from, _to, _amount, _date, _memo, _error }) panel.Children.Add(e);
        Content = panel;

        _to.SelectionChanged += (_, _) => Update();
        _amount.TextChanged += (_, _) => Update();
        _date.TextChanged += (_, _) => Update();
        PrimaryButtonClick += Transfer;
        Update();
        Opened += (_, _) => _amount.Focus(FocusState.Keyboard);
    }

    DateOnly? Date => Format.ParseDate(_date.Text, DateOnly.FromDateTime(DateTime.Today));
    long? Cents => LedgerCoreMethods.ParseMoney(_amount.Text);

    void Update() => IsPrimaryButtonEnabled =
        _to.SelectedIndex >= 0 && Cents > 0 && Date is not null;

    void Transfer(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        var to = _others[_to.SelectedIndex];
        try
        {
            // Before the transfer: if this fails, trying again can't make the transfer twice.
            _file.SetSetting(_key, to.Id.ToString());
            Made = _file.TransferMoney(_from.Id, to.Id, Cents!.Value, Format.Iso(Date!.Value), _memo.Text);
        }
        catch (LedgerException e) { _error.Text = e.Message; args.Cancel = true; }
    }
}
