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

    /// The new lines (amounts signed from the account's point of view), set when Done is clicked.
    internal SplitInput[]? Lines { get; private set; }

    internal SplitEditor(XamlRoot root, Names names, long accountId, EditRow row) : base(root, $"Split: {Payee(row) ?? "New Entry"}", "Done")
    {
        _names = names;
        _accountId = accountId;
        var deposit = row.DepositBox.Text.Trim();
        var typed = deposit.Length > 0 ? deposit : row.PaymentBox.Text.Trim();
        _sign = deposit.Length > 0 ? 1 : -1;
        // An entry that is already split takes the total of its lines, whatever they add up to; a new split must add up to
        // the amount typed (N1).
        _total = row.KeptSplits is not null || typed.Length == 0 ? null : LedgerCoreMethods.ParseMoney(typed);

        Resources["ContentDialogMaxWidth"] = 760d;
        PrimaryButtonClick += Done;

        var header = Line3("Category", "Memo", "Amount");
        var content = new StackPanel { Spacing = 8, Width = 640 };
        content.Children.Add(_totalText);
        content.Children.Add(header);
        content.Children.Add(new ScrollViewer { Content = _rows, MaxHeight = 320, Padding = new Thickness(0, 0, 16, 0) });
        content.Children.Add(Error);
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

    static string? Payee(EditRow row) => row.PayeeBox.Text.Trim() is { Length: > 0 } p ? p : null;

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
        var a = new TextBox { Text = amount, PlaceholderText = "Amount", TextAlignment = TextAlignment.Right, InputScope = Number() }.Tidy();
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

    void Update()
    {
        var sum = Entries.Sum(_lines.Select(l => l.Amount.Text));
        var remaining = Entries.Remaining(_total, sum);
        _totalText.Text = $"Total {Format.Money(_total ?? sum ?? 0)}";
        _remainingText.Text = $"Remaining {(remaining is { } r ? Format.Money(r) : "—")}";
        _remainingText.Style = remaining == 0 ? TextStyles.Secondary : TextStyles.Negative;
        IsPrimaryButtonEnabled = remaining == 0;
    }

    void Done(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        Lines = Entries.SplitLines(_lines.Select(l => (l.Category.Text, l.Memo.Text, l.Amount.Text)), _sign, _names, out var problem);
        Error.Text = problem ?? "";
        args.Cancel = Lines is null;
    }
}

/// Wireframe 4, like the Mac's TransferMoneySheet. From and To start as the last transfer's until Ledger quits, else From is
/// the account on screen and To the account last used from there (kept in the .ldg file); both can be changed, so money can
/// come in too (Chris, 2026-12-05). With `payCents` it is Pay <card> after a card's reconcile: the card is To, the statement
/// balance the amount, From the account last used to pay it, else the first checking or cash account (Chris, 2026-12-06).
sealed partial class TransferMoneyDialog : Dialog
{
    readonly LedgerFile _file;
    /// Open accounts, and the one on screen even if it is closed, in the order From and To list them.
    readonly Account[] _open;
    readonly Account _account;
    readonly long? _payCents;
    /// After a card's reconcile: Record Payment finishes it first (with an adjustment if true); Cancel leaves it unfinished.
    readonly bool? _finishReconcile;
    /// The reconcile finished but the transfer failed: a second Record Payment doesn't finish it again.
    bool _reconciled;
    readonly ComboBox _from = new() { Header = "From", HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly ComboBox _to = new() { Header = "To", HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly TextBox _amount = new TextBox { Header = "Amount", PlaceholderText = "0.00" }.Tidy();
    readonly TextBox _date = new() { Header = "Date" };
    readonly TextBox _memo = new() { Header = "Memo" };

    /// The last transfer's From and To, so a batch of them needs no picking. In memory only: a restart forgets it.
    static (long From, long To)? _lastPair;

    /// Another file was opened: its accounts aren't the ones remembered.
    internal static void Forget() => _lastPair = null;

    /// The new entry's id in the From account, set after a transfer.
    internal long? Made { get; private set; }
    /// The reconcile was finished here (Pay <card>), even if the transfer then failed.
    internal bool Reconciled => _reconciled;

    internal TransferMoneyDialog(XamlRoot root, LedgerFile file, long account, long? payCents = null, bool? finishReconcile = null)
        : base(root, "Transfer Money", payCents is null ? "Transfer" : "Record Payment")
    {
        _file = file;
        _payCents = payCents;
        _finishReconcile = finishReconcile;
        _open = file.Accounts().Where(a => !a.Closed || a.Id == account).ToArray();
        _account = _open.First(a => a.Id == account);
        if (payCents is not null) Title = $"Pay {_account.Name}";
        var names = _open.Select(a => a.Name).ToList();
        _from.ItemsSource = names;
        _to.ItemsSource = names.ToList();

        if (payCents is { } p)
        {
            Select(_to, account);
            Select(_from, Saved(PayFromKey) ?? _open.FirstOrDefault(a => a.Id != account && a.Kind is AccountKind.Checking or AccountKind.Cash)?.Id);
            _amount.Text = Format.Money(p);
        }
        else if (_lastPair is { } pair && Index(pair.From) >= 0 && Index(pair.To) >= 0)
        {
            Select(_from, pair.From);
            Select(_to, pair.To);
        }
        else
        {
            Select(_from, account);
            Select(_to, LastTo(account));
        }
        // Like a new register entry: the date of the last new entry or transfer saved, else today (Chris, 2026-12-05).
        _date.Text = Format.Date(payCents is null ? AccountView.LastNewDate ?? Format.Iso(Format.Today) : Format.Iso(Format.Today));
        DateKeys.Attach(_date);

        var panel = new StackPanel { Spacing = 12, Width = 360 };
        foreach (var e in new FrameworkElement[] { _from, _to, _amount, _date, _memo, Error }) panel.Children.Add(e);
        Content = panel;

        // A new From starts with the account last sent to from there, unless To is already set to another one.
        _from.SelectionChanged += (_, _) =>
        {
            if (_payCents is null && From is { } f && To?.Id == f.Id) Select(_to, LastTo(f.Id));
            Update();
        };
        _to.SelectionChanged += (_, _) => Update();
        _amount.TextChanged += (_, _) => Update();
        _date.TextChanged += (_, _) => Update();
        PrimaryButtonClick += Transfer;
        Update();
        Opened += (_, _) => _amount.Focus(FocusState.Keyboard);
    }

    string PayFromKey => $"transfer.payFrom.{_account.Id}";
    Account? From => _from.SelectedIndex >= 0 ? _open[_from.SelectedIndex] : null;
    Account? To => _to.SelectedIndex >= 0 ? _open[_to.SelectedIndex] : null;
    DateOnly? Date => Format.ParseDate(_date.Text, Format.Today);
    long? Cents => LedgerCoreMethods.ParseMoney(_amount.Text);

    int Index(long? id) => Array.FindIndex(_open, a => a.Id == id);
    void Select(ComboBox box, long? id) => box.SelectedIndex = Index(id);

    /// A saved account id, if that account is still listed.
    long? Saved(string key) => long.TryParse(_file.Setting(key), out var id) && Index(id) >= 0 ? id : null;

    /// The last one may have been closed since; then it's the first other account in the list.
    long? LastTo(long from) => Saved($"transfer.to.{from}") is { } id && id != from ? id : _open.FirstOrDefault(a => a.Id != from)?.Id;

    // Transfer is off while From and To are the same.
    void Update() => IsPrimaryButtonEnabled = From is { } f && To is { } t && f.Id != t.Id && Cents > 0 && Date is not null;

    void Transfer(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        var (from, to) = (From!, To!);
        var iso = Format.Iso(Date!.Value);
        try
        {
            if (_finishReconcile is { } adjust && !_reconciled)
            {
                _file.FinishReconcile(_account.Id, adjust);
                _reconciled = true;
            }
            // Before the transfer: if this fails, trying again can't make the transfer twice.
            _file.SetSetting(_payCents is null ? $"transfer.to.{from.Id}" : PayFromKey, (_payCents is null ? to.Id : from.Id).ToString());
            Made = _file.TransferMoney(from.Id, to.Id, Cents!.Value, iso, _memo.Text);
        }
        catch (LedgerException e) { Error.Text = e.Message; args.Cancel = true; return; }
        // A transfer sets the date for the next new entry too.
        AccountView.LastNewDate = iso == Format.Iso(Format.Today) ? null : iso;
        if (_payCents is null) _lastPair = (from.Id, to.Id);
    }
}
