using LedgerKit;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using uniffi.ledger_core;

namespace Ledger;

/// Register column widths (the same fixed columns as the Mac) and font size, scaled by View → Text Size.
/// Read once when a register is built; changing the text size rebuilds the register.
public static class Cols
{
    public static double Scale { get; private set; } = 1;
    public static double FontSize { get; private set; } = 14;
    public static void Use(TextSize size) => (FontSize, Scale) = size switch
    {
        TextSize.Small => (12d, 0.88),
        TextSize.Large => (17d, 1.2),
        _ => (14d, 1d),
    };
    static GridLength W(double px) => new(px * Scale);
    public static GridLength Date => W(116); // room for 12/31/2026 plus the text box's clear button
    public static GridLength Chk => W(60);
    public static GridLength Amount => W(96);
    public static GridLength Clr => W(36);
    public static GridLength Balance => W(108);
    public static GridLength Category => W(240);
}

/// A saved entry as plain text for the read-only two-line row.
public sealed class ReadItem
{
    public long Id { get; init; }
    public string Date { get; init; } = "";
    public string Chk { get; init; } = "";
    public string Payee { get; init; } = "";
    public string Payment { get; init; } = "";
    public string Clr { get; init; } = "";
    public string Deposit { get; init; } = "";
    public string Balance { get; init; } = "";
    public Brush? BalanceBrush { get; init; }
    public string Category { get; init; } = "";
    public string Memo { get; init; } = "";
}

/// The one row being edited (or the blank new row at the bottom).
public sealed class EditItem(EditRow row, long id)
{
    public const long NewRow = -1;
    public EditRow Row { get; } = row;
    public long Id { get; } = id;
    public bool IsNew => Id == NewRow;
}

/// Category full names by id and transfer names ("[Savings]") by account id, and both back by lowercased name.
internal sealed class Names
{
    readonly Dictionary<long, string> _categories = [], _transfers = [];
    readonly Dictionary<string, long> _categoryIds = [], _transferIds = [];

    internal Names(LedgerFile file)
    {
        foreach (var c in file.Categories("", CategoryFilter.All))
        {
            if (c.Kind == "transfer") { _transfers[c.Id] = c.FullName; _transferIds[c.FullName.ToLowerInvariant()] = c.Id; }
            else { _categories[c.Id] = c.FullName; _categoryIds[c.FullName.ToLowerInvariant()] = c.Id; }
        }
    }

    internal string Category(long id) => _categories.GetValueOrDefault(id, "");

    /// A split line's name: "[Account]" for a transfer, else the category.
    internal string Of(long? categoryId, long? transferAccountId) =>
        transferAccountId is { } a ? _transfers.GetValueOrDefault(a, "[?]") : categoryId is { } c ? Category(c) : "";

    /// Category text as typed → (category, transfer account), or null with `problem` set.
    internal (long? Category, long? Transfer)? Parse(string text, out string? problem)
    {
        problem = null;
        var name = text.Trim();
        if (name.Length == 0) return (null, null);
        if (name.StartsWith('['))
        {
            if (_transferIds.TryGetValue(name.ToLowerInvariant(), out var a)) return (null, a);
            problem = $"There's no account named {name}.";
        }
        else
        {
            if (_categoryIds.TryGetValue(name.ToLowerInvariant(), out var c)) return (c, null);
            problem = $"There's no category named {name}.";
        }
        return null;
    }

    /// Category box suggestions: categories and other accounts' transfer names containing `q`.
    internal List<string>? Suggest(string q, long accountId)
    {
        q = q.Trim();
        return q.Length == 0 ? null : _categories.Values.Concat(_transfers.Where(t => t.Key != accountId).Select(t => t.Value))
            .Where(n => n.Contains(q, StringComparison.OrdinalIgnoreCase)).Order().Take(12).ToList();
    }
}

public sealed partial class RowTemplates : DataTemplateSelector
{
    public DataTemplate? Read { get; set; }
    public DataTemplate? Edit { get; set; }
    protected override DataTemplate? SelectTemplateCore(object item) => item is EditItem ? Edit : Read;
    protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container) => SelectTemplateCore(item);
}
