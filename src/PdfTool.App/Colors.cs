using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;
using PdfTool.Core;

namespace PdfTool.App;

/// <summary>The color lists in the options bar: named colors, any added since, and "Other…".</summary>
internal static class Colors
{
    private static readonly string[] Names = ["Black", "White", "Gray", "Red", "Orange", "Yellow", "Green", "Blue", "Purple"];
    private static readonly object Other = new(), None = new();

    /// <param name="none">What to call the choice of no color, or null if there must be one.</param>
    public static void Fill(ComboBox box, Rgb? selected, string? none)
    {
        if (none is not null) box.Items.Add(new ComboBoxItem { Content = none, Tag = None });
        foreach (var name in Names) box.Items.Add(Item(name, Rgb.Parse(name)));
        box.Items.Add(new ComboBoxItem { Content = "Other…", Tag = Other });
        Select(box, selected);
    }

    public static Rgb? Selected(ComboBox box) => box.SelectedItem is ComboBoxItem { Tag: Rgb color } ? color : null;

    public static void Select(ComboBox box, Rgb? color)
    {
        var item = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => color is { } c ? c.Equals(i.Tag) : i.Tag == None);
        if (item is null) box.Items.Insert(box.Items.Count - 1, item = Item(color.ToString()!, color!.Value));
        box.SelectedItem = item;
    }

    /// <summary>If "Other…" was just picked, asks for a color. True if this event needs no further handling.</summary>
    public static bool AskIfOther(ComboBox box, RoutedEventArgs e, Window owner)
    {
        if (box.SelectedItem is not ComboBoxItem item || item.Tag != Other) return false;
        var previous = (e as SelectionChangedEventArgs)?.RemovedItems.OfType<ComboBoxItem>().FirstOrDefault();
        box.IsDropDownOpen = false;
        var dialog = new ColorDialog(previous?.Tag as Rgb? ?? Rgb.Black) { Owner = owner };
        // Either way this selects something else, which raises the event again.
        if (dialog.ShowDialog() == true) Select(box, dialog.Color);
        else box.SelectedItem = previous;
        return true;
    }

    private static ComboBoxItem Item(string name, Rgb color)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new Rectangle { Width = 14, Height = 14, Margin = new(0, 0, 7, 0), Fill = color.ToBrush(), Stroke = System.Windows.Media.Brushes.Gray, StrokeThickness = 1, VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
        var item = new ComboBoxItem { Content = row, Tag = color };
        System.Windows.Automation.AutomationProperties.SetName(item, name);
        return item;
    }
}
