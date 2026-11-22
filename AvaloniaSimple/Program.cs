// 收款单: the simplest entry table in Avalonia, the same as the web and Qt samples.
// Every cell is a plain input box; Tab right, Enter down; Enter on a typed-in last row adds a row;
// 客户 is a searchable drop-down (AutoCompleteBox); a used row that was left with a required cell empty shows it red.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;

class App : Application
{
    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        RequestedThemeVariant = ThemeVariant.Light;
        // Cells: no border, no focus underline, no hover/focus background — just the caret.
        Styles.Add(new StyleInclude(new Uri("avares://ledgerline_ava_simple/")) { Source = new Uri("avares://ledgerline_ava_simple/Cells.axaml") });
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime d) d.MainWindow = new Sheet();
        base.OnFrameworkInitializationCompleted();
    }
}

class Sheet : Window
{
    static readonly string[] Titles = { "日期 *", "客户 *", "金额 *", "发票", "摘要" };
    static readonly bool[] Required = { true, true, true, false, false };
    static readonly double[] Widths = { 130, 280, 120, 120, 260 };
    const int Date = 0, Customer = 1, Amount = 2;
    static readonly IBrush Line = new SolidColorBrush(Color.Parse("#cccccc"));
    static readonly IBrush Missing = new SolidColorBrush(Color.Parse("#fde2e2"));

    readonly StackPanel rowsPanel = new();
    readonly TextBlock total = new() { FontWeight = FontWeight.SemiBold, Margin = new Thickness(2, 8) };
    readonly List<Control[]> rows = new();
    readonly List<string> customers;
    int currentRow = -1;

    public Sheet()
    {
        Title = "收款单 — Ledgerline（Avalonia 简单版）";
        Width = 1000; Height = 420;
        FontFamily = new FontFamily("Microsoft YaHei UI");
        FontSize = 14;
        Background = Brushes.White;

        string[] names = {
            "Angkor Build Co., Ltd.", "Phnom Penh Fresh Mart", "Bangkok Import Co., Ltd.", "Siem Reap Hotel Supply", "Mekong Trading",
            "Battambang Rice Mill", "Kampot Pepper Export", "Sihanoukville Port Logistics", "Golden Cement Co., Ltd.", "Royal Garment Factory",
            "Tonle Sap Fisheries", "Lucky Supermarket", "Aeon Mall Phnom Penh", "Chip Mong Group", "Prince Real Estate",
            "Smart Axiata", "Cellcard", "ABA Leasing", "Vattanac Properties", "Khmer Brewery",
            "Cambodia Beverage Co.", "Hanuman Beverages", "Coca-Cola Cambodia", "Sokha Hotels", "NagaWorld Resort",
            "金边建材贸易", "暹粒五星酒店", "西港物流中心", "柬华五金批发", "吴哥电子商城",
            "湄公河食品", "百达塑料制品", "金塔家具厂", "新世纪超市", "大华纺织",
            "Saigon Steel JSC", "Hanoi Packaging Co.", "Da Nang Seafood", "Thai Union Foods", "Siam Paper Co.",
            "Chiang Mai Crafts", "Pattaya Resort Group", "Vientiane Coffee", "Yangon Textiles", "Kuala Lumpur Electric",
            "Singapore Marine Supply", "Jakarta Rubber Ltd.", "Manila Printing Press", "Shenzhen Electronics", "Guangzhou Hardware Co." };
        customers = names.Select((n, i) => $"C{(i + 1) * 10:00000} {n}").ToList();

        var header = new StackPanel { Orientation = Orientation.Horizontal };
        for (int c = 0; c < Titles.Length; c++)
            header.Children.Add(new Border
            {
                Width = Widths[c], Background = new SolidColorBrush(Color.Parse("#f3f3f3")),
                BorderBrush = Line, BorderThickness = new Thickness(c == 0 ? 1 : 0, 1, 1, 1),
                Child = new TextBlock { Text = Titles[c], FontWeight = FontWeight.SemiBold, Margin = new Thickness(8, 6),
                    HorizontalAlignment = c == Amount ? HorizontalAlignment.Right : HorizontalAlignment.Left },
            });

        var body = new StackPanel { Margin = new Thickness(24) };
        body.Children.Add(new TextBlock { Text = "收款单", FontSize = 22, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 12) });
        body.Children.Add(header);
        body.Children.Add(rowsPanel);
        body.Children.Add(total);
        Content = new ScrollViewer { Content = body };

        AddRow();
        // Enter / Shift+Enter: caught before the cell, unless the customer list is open (then Enter picks).
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        Opened += (_, _) => Focus(0, Date);
    }

    void AddRow()
    {
        var cells = new Control[Titles.Length];
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        int row = rows.Count;
        for (int c = 0; c < Titles.Length; c++)
        {
            Control input;
            if (c == Customer)
            {
                var box = new AutoCompleteBox
                {
                    ItemsSource = customers, FilterMode = AutoCompleteFilterMode.Contains,   // code or any part of the name
                    MinimumPrefixLength = 0, MaxDropDownHeight = 260, Classes = { "cell" },
                };
                box.GotFocus += (_, _) => { if (!box.IsDropDownOpen) box.IsDropDownOpen = true; };
                box.TextChanged += (_, _) => Changed(box);
                input = box;
            }
            else
            {
                var box = new TextBox { Classes = { "cell" }, TextAlignment = c == Amount ? TextAlignment.Right : TextAlignment.Left };
                box.TextChanged += (_, _) => Changed(box);
                input = box;
            }
            input.GotFocus += (_, _) => { if (currentRow != row) { currentRow = row; CheckRequired(); } };
            cells[c] = input;
            line.Children.Add(new Border
            {
                Width = Widths[c], Height = 34, BorderBrush = Line, BorderThickness = new Thickness(c == 0 ? 1 : 0, 0, 1, 1),
                Background = Brushes.Transparent, Child = input,
            });
        }
        rows.Add(cells);
        rowsPanel.Children.Add(line);
    }

    static string TextOf(Control c) => (c is TextBox t ? t.Text : ((AutoCompleteBox)c).Text) ?? "";
    static Border CellOf(Control c) => (Border)c.Parent!;
    bool Used(Control[] r) => r.Any(c => TextOf(c).Trim().Length > 0);

    void Changed(Control c)
    {
        if (TextOf(c).Trim().Length > 0) CellOf(c).Background = Brushes.Transparent;   // filled in: red goes away at once
        UpdateTotal();
    }

    void Focus(int row, int col) => Dispatcher.UIThread.Post(() => rows[row][col].Focus());

    void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        var src = e.Source as Control;
        var box = src?.FindAncestorOfType<AutoCompleteBox>(true) ?? src as AutoCompleteBox;
        if (box is { IsDropDownOpen: true }) return;                        // Enter picks from the list
        for (int r = 0; r < rows.Count; r++)
            for (int c = 0; c < Titles.Length; c++)
                if (rows[r][c] == src || rows[r][c] == box || (src != null && src.FindAncestorOfType<Control>() == rows[r][c]))
                {
                    e.Handled = true;
                    bool up = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
                    if (up) { if (r > 0) Focus(r - 1, c); return; }
                    if (r < rows.Count - 1) { Focus(r + 1, c); return; }
                    if (Used(rows[r])) { AddRow(); Focus(r + 1, Date); }    // Enter on a typed-in last row adds a row
                    return;
                }
    }

    // A row someone typed in and has left shows its empty required cells in red; empty rows and the current row don't.
    void CheckRequired()
    {
        for (int r = 0; r < rows.Count; r++)
        {
            bool used = Used(rows[r]);
            for (int c = 0; c < Titles.Length; c++)
                CellOf(rows[r][c]).Background = used && r != currentRow && Required[c] && TextOf(rows[r][c]).Trim().Length == 0
                    ? Missing : Brushes.Transparent;
        }
    }

    void UpdateTotal()
    {
        decimal sum = 0;
        foreach (var r in rows)
            if (decimal.TryParse(TextOf(r[Amount]).Replace(",", ""), NumberStyles.Number, CultureInfo.InvariantCulture, out var v)) sum += v;
        total.Text = "合计：" + sum.ToString("N2", CultureInfo.InvariantCulture);
    }
}

static class Program
{
    [STAThread]
    public static void Main(string[] args) =>
        AppBuilder.Configure<App>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);
}

static class Ext
{
    public static T? FindAncestorOfType<T>(this Control c, bool includeSelf = false) where T : class
    {
        Control? p = includeSelf ? c : c.Parent as Control;
        while (p != null) { if (p is T t) return t; p = p.Parent as Control; }
        // Template parts (the TextBox inside an AutoCompleteBox) are reached through TemplatedParent.
        return (c.TemplatedParent as Control)?.FindAncestorOfType<T>(true);
    }
}
