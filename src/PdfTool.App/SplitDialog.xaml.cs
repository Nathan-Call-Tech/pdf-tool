using System.Windows;
using PdfTool.Core;

namespace PdfTool.App;

public partial class SplitDialog : Window
{
    private readonly int _pageCount;

    public List<List<int>> Groups { get; private set; } = [];

    public SplitDialog(int pageCount)
    {
        InitializeComponent();
        _pageCount = pageCount;
    }

    private void CountBox_GotFocus(object sender, RoutedEventArgs e) => ByCount.IsChecked = true;
    private void RangesBox_GotFocus(object sender, RoutedEventArgs e) => ByRanges.IsChecked = true;

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (ByCount.IsChecked == true)
            {
                if (!int.TryParse(CountBox.Text, out int n) || n < 1) throw new PdfToolException("Enter how many pages go in each file: 1 or more.");
                Groups = Enumerable.Range(0, _pageCount).Chunk(n).Select(c => c.ToList()).ToList();
            }
            else
            {
                Groups = RangesBox.Text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(r => PageRanges.Parse(r, _pageCount)).ToList();
                if (Groups.Count == 0) throw new PdfToolException("Enter at least one group of pages, for example 1-3; 4-6.");
            }
            DialogResult = true;
        }
        catch (PdfToolException error) { Dialogs.Error(error.Message); }
    }
}
