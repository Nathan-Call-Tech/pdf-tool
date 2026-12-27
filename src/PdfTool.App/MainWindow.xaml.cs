using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using PdfTool.Core;

namespace PdfTool.App;

/// <summary>The document side of the window: files, pages and commands. Working on the page itself is in MainWindow.Page.cs.</summary>
public partial class MainWindow : Window
{
    private const string PdfFilter = "PDF files (*.pdf)|*.pdf";
    private const string PagesFormat = "PdfTool.Pages";

    private readonly ObservableCollection<PageItem> _pages = [];
    private EditorSession? _session;

    internal EditorSession? Session => _session;

    public MainWindow()
    {
        InitializeComponent();
        PagesList.ItemsSource = _pages;
        Colors.Fill(ColorBox, Rgb.Black, none: null);
        SetUpShapeOptions();
        ShowThemeButton();
        RefreshDocument();
    }

    private void ShowThemeButton() => ThemeButton.Content = Theme.IsDark ? "Light mode" : "Dark mode";

    internal void Theme_Click(object sender, RoutedEventArgs e)
    {
        Theme.Apply(!Theme.IsDark);
        Theme.Remember();
        ShowThemeButton();
        RefreshShapes();
    }

    // ---- Running commands ----

    /// <summary>Runs one action. Expected problems become a message, and the document stays as it was.</summary>
    private bool Try(Action action)
    {
        var cursor = Mouse.OverrideCursor;
        Mouse.OverrideCursor = Cursors.Wait;
        try
        {
            action();
            return true;
        }
        catch (PdfToolException e)
        {
            Mouse.OverrideCursor = cursor;
            Dialogs.Error(e.Message);
            return false;
        }
        finally { Mouse.OverrideCursor = cursor; }
    }

    private void Status(string text) => StatusText.Text = text;

    private static string Count(int pages) => $"{pages} page{(pages == 1 ? "" : "s")}";

    // ---- Files ----

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = PdfFilter };
        if (dialog.ShowDialog(this) == true) OpenFiles([dialog.FileName]);
    }

    private void Merge_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = PdfFilter, Multiselect = true, Title = "Choose the PDFs to merge" };
        if (dialog.ShowDialog(this) != true) return;
        var files = dialog.FileNames.Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        if (_session is null) OpenFiles(files);
        else InsertFiles(files, CurrentPage + 1);
    }

    /// <summary>Opens one file, or combines several into a new document.</summary>
    internal void OpenFiles(IReadOnlyList<string> files)
    {
        if (!FinishEditing() || !OkToLeave()) return;
        Try(() =>
        {
            var next = files.Count == 1 ? EditorSession.Open(files[0]) : EditorSession.Combine(files);
            _session?.Dispose();
            _session = next;
            _pages.Clear();
            _fit = true;
            RefreshDocument();
            PagesList.SelectedIndex = 0;
            Status(files.Count > 1 ? $"Combined {files.Count} files. Drag pages on the left to reorder them, then save."
                : next.WasDigitallySigned ? "This PDF has a digital signature. Changing it makes that signature invalid, so save changes as a copy."
                : "");
        });
        if (files.Count > 1 && _session?.FilePath is null) WarnAboutLayers(files);
    }

    internal void InsertFiles(IReadOnlyList<string> files, int at)
    {
        if (_session is null) { OpenFiles(files); return; }
        if (!FinishEditing()) return;
        int added = 0;
        if (!Try(() => { added = _session.InsertFiles(files, at); RefreshDocument(); })) return;
        SelectPages(Enumerable.Range(at, added));
        Status($"Added {Count(added)}.");
        WarnAboutLayers(files);
    }

    private void WarnAboutLayers(IEnumerable<string> files)
    {
        var layered = new List<string>();
        Try(() => layered = files.Where(f => Operations.HasLayers(Operations.ReadPdf(f))).Select(f => Path.GetFileName(f)!).ToList());
        if (layered.Count > 0) Dialogs.Error($"{string.Join(", ", layered)} {Operations.LayersWarning}");
    }

    private void Save_Click(object sender, RoutedEventArgs e) => Save();
    private void SaveAs_Click(object sender, RoutedEventArgs e) => SaveAs();

    private bool Save()
    {
        if (_session is null || !FinishEditing()) return false;
        if (_session.FilePath is null) return SaveAs();
        if (!_session.IsModified) return true;
        if (_session.WasDigitallySigned && !Dialogs.Confirm(
            "The original file has a digital signature. Saving over it makes that signature invalid.\n\nSave over the original? Choose Cancel to use “Save as” instead."))
            return false;
        return SaveTo(_session.FilePath);
    }

    private bool SaveAs()
    {
        if (_session is null || !FinishEditing()) return false;
        var path = AskWhereToSave(_session.FilePath is null ? "Combined.pdf" : Path.GetFileName(_session.FilePath));
        return path is not null && SaveTo(path);
    }

    internal bool SaveTo(string path)
    {
        if (!Try(() => _session!.Save(path))) return false;
        RefreshDocument();
        Status($"Saved to {path}");
        return true;
    }

    private string? AskWhereToSave(string name)
    {
        var dialog = new SaveFileDialog
        {
            Filter = PdfFilter,
            DefaultExt = ".pdf",
            FileName = name,
            InitialDirectory = _session?.FilePath is { } p ? Path.GetDirectoryName(p) : null,
        };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    private bool OkToLeave()
    {
        if (_session is not { IsModified: true }) return true;
        return Dialogs.AskToSave($"Save changes to {DocumentName}?") switch
        {
            MessageBoxResult.Yes => Save(),
            MessageBoxResult.No => true,
            _ => false,
        };
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (!FinishEditing() || !OkToLeave()) e.Cancel = true;
        else _session?.Dispose();
    }

    private string DocumentName => _session?.FilePath is { } path ? Path.GetFileName(path) : "Combined.pdf";

    // ---- Keeping the window in step with the document ----

    private void RefreshDocument()
    {
        bool open = _session is not null;
        Title = open ? $"{(_session!.IsModified ? "● " : "")}{DocumentName} - PDF Tool" : "PDF Tool";
        Welcome.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
        Scroller.Visibility = PagesPanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        SaveButton.IsEnabled = SaveAsButton.IsEnabled = ToolButtons.IsEnabled = ZoomButtons.IsEnabled = open;
        UndoButton.IsEnabled = _session?.CanUndo ?? false;
        RedoButton.IsEnabled = _session?.CanRedo ?? false;
        ShowTool();
        if (!open) return;

        // Pages keep their item, and so their picture and selection, unless they changed.
        int current = CurrentPage;
        var known = _pages.ToDictionary(p => p.Id);
        for (int i = 0; i < _session!.Pages.Count; i++)
        {
            var id = _session.Pages[i];
            if (i >= _pages.Count || _pages[i].Id != id)
            {
                if (known.TryGetValue(id, out var item) && _pages.IndexOf(item) is var from and >= 0) _pages.Move(from, i);
                else _pages.Insert(i, new PageItem(id, RenderThumbnail));
            }
            _pages[i].Number = i + 1;
        }
        while (_pages.Count > _session.Pages.Count) _pages.RemoveAt(_pages.Count - 1);
        if (PagesList.SelectedIndex < 0) PagesList.SelectedIndex = Math.Clamp(current, 0, _pages.Count - 1);
        ShowPage();
    }

    private async Task<RenderedPage?> RenderThumbnail(Guid id)
    {
        if (_session is null) return null;
        var doc = _session.Doc;
        int page = _session.Pages.ToList().IndexOf(id);
        if (page < 0) return null;
        return await Task.Run(() =>
        {
            try
            {
                var size = doc.GetPageSize(page);
                return doc.Render(page, Math.Min(260 / size.Width, 300 / size.Height));
            }
            catch (ObjectDisposedException) { return null; }
        });
    }

    // ---- Page list ----

    private PageItem? _currentItem;

    private int CurrentPage => _currentItem is null ? 0 : Math.Max(0, _pages.IndexOf(_currentItem));

    internal List<int> SelectedPages => PagesList.SelectedItems.Cast<PageItem>().Select(_pages.IndexOf).Order().ToList();

    internal void SelectPages(IEnumerable<int> pages)
    {
        var items = pages.Select(i => _pages[i]).ToList();
        PagesList.SelectedItems.Clear();
        foreach (var item in items) PagesList.SelectedItems.Add(item);
        if (items.Count == 0) return;
        _currentItem = items[0];
        PagesList.ScrollIntoView(items[0]);
        ShowPage();
    }

    private void PagesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var previous = _currentItem;
        if (e.AddedItems.Count > 0) _currentItem = (PageItem)e.AddedItems[^1]!;
        else if (_currentItem is null || !PagesList.SelectedItems.Contains(_currentItem)) _currentItem = PagesList.SelectedItem as PageItem ?? _currentItem;
        if (previous == _currentItem) return;
        ClearSelection();
        if (previous is not null && _pages.IndexOf(previous) is var old and >= 0) FinishEditing(old);
        else CancelEditing();
        ShowPage();
        Scroller.ScrollToTop();
    }

    /// <summary>Applies a change to the selected pages.</summary>
    private void ChangePages(Func<EditorSession, List<int>, string> change)
    {
        if (_session is null || !FinishEditing()) return;
        var pages = SelectedPages;
        if (pages.Count == 0) return;
        Try(() =>
        {
            var message = change(_session, pages);
            RefreshDocument();
            Status(message);
        });
    }

    internal void MoveSelected(int before)
    {
        int to = 0, count = 0;
        ChangePages((s, pages) =>
        {
            (to, count) = (s.MovePages(pages, before), pages.Count);
            return $"Moved {Count(count)}.";
        });
        if (count > 0) SelectPages(Enumerable.Range(to, count));
    }

    private void MoveUp_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedPages is [var first, ..]) MoveSelected(Math.Max(0, first - 1));
    }

    private void MoveDown_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedPages is [.., var last]) MoveSelected(Math.Min(_pages.Count, last + 2));
    }

    internal void Rotate_Click(object sender, RoutedEventArgs e)
    {
        var selected = SelectedPages;
        ChangePages((s, pages) =>
        {
            s.RotatePages(pages, 90);
            return $"Rotated {Count(pages.Count)}.";
        });
        SelectPages(selected);
    }

    internal void Delete_Click(object sender, RoutedEventArgs e) => ChangePages((s, pages) =>
    {
        s.DeletePages(pages);
        return $"Deleted {Count(pages.Count)}. Undo brings them back.";
    });

    private void Extract_Click(object sender, RoutedEventArgs e)
    {
        if (_session is null || !FinishEditing()) return;
        var pages = SelectedPages;
        if (pages.Count == 0 || AskWhereToSave($"{Path.GetFileNameWithoutExtension(DocumentName)} pages.pdf") is not { } path) return;
        if (string.Equals(path, _session.FilePath, StringComparison.OrdinalIgnoreCase))
        {
            Dialogs.Error("That is the PDF you have open. Choose another name for the extracted pages.");
            return;
        }
        if (Try(() => Operations.WritePdf(path, Operations.Extract(_session.Pdf, pages)))) Status($"Saved {Count(pages.Count)} to {path}");
        WarnAboutOwnLayers();
    }

    private void Split_Click(object sender, RoutedEventArgs e)
    {
        if (_session is null || !FinishEditing()) return;
        var dialog = new SplitDialog(_pages.Count) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        var picker = new OpenFolderDialog { Title = "Choose a folder for the new files" };
        if (picker.ShowDialog(this) != true) return;
        SplitInto(picker.FolderName, dialog.Groups);
    }

    internal void SplitInto(string folder, IReadOnlyList<IReadOnlyList<int>> groups)
    {
        var stem = Path.GetFileNameWithoutExtension(DocumentName);
        if (Try(() => CommandLine.SplitTo(_session!.Pdf, groups, folder, stem, overwrite: false)))
            Status($"Saved {groups.Count} file{(groups.Count == 1 ? "" : "s")} to {folder}");
        WarnAboutOwnLayers();
    }

    private void WarnAboutOwnLayers()
    {
        if (Operations.HasLayers(_session!.Pdf)) Dialogs.Error($"{DocumentName} {Operations.LayersWarning}");
    }

    private void Undo_Click(object sender, RoutedEventArgs e) => Step(s => s.Undo(), "Undone.");
    private void Redo_Click(object sender, RoutedEventArgs e) => Step(s => s.Redo(), "Redone.");

    internal void Step(Action<EditorSession> step, string message)
    {
        if (_session is null) return;
        CancelDrag();
        if (_editor is not null) { CancelEditing(); return; } // undo while typing just drops the text box
        Try(() => { step(_session); RefreshDocument(); Status(message); });
    }

    // ---- Dragging pages and files ----

    private Point _dragStart;
    private ListBoxItem? _pressed;

    private void PagesList_MouseDown(object sender, MouseButtonEventArgs e)
    {
        ClearSelection(); // or Delete would be ambiguous
        _dragStart = e.GetPosition(PagesList);
        _pressed = ItemAt(e.OriginalSource);
        // Pressing on a page that is part of a selection must not drop the others, or a group could never be dragged.
        if (_pressed is { IsSelected: true } && Keyboard.Modifiers == ModifierKeys.None && PagesList.SelectedItems.Count > 1)
        {
            _pressed.Focus();
            e.Handled = true;
        }
    }

    private void PagesList_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_pressed is not null && Keyboard.Modifiers == ModifierKeys.None && PagesList.SelectedItems.Count > 1 && ItemAt(e.OriginalSource) == _pressed)
            SelectPages([_pages.IndexOf((PageItem)_pressed.DataContext)]);
        _pressed = null;
    }

    private void PagesList_MouseMove(object sender, MouseEventArgs e)
    {
        if (_pressed is null || e.LeftButton != MouseButtonState.Pressed) return;
        var moved = e.GetPosition(PagesList) - _dragStart;
        if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _pressed = null;
        DragDrop.DoDragDrop(PagesList, new DataObject(PagesFormat, "pages"), DragDropEffects.Move);
        ClearDropMarks();
    }

    private static ListBoxItem? ItemAt(object source)
    {
        var at = source as DependencyObject;
        while (at is not null and not ListBoxItem) at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at);
        return at as ListBoxItem;
    }

    private static List<string> PdfsIn(IDataObject data) =>
        data.GetData(DataFormats.FileDrop) is string[] files ? files.Where(f => f.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)).ToList() : [];

    /// <summary>Which page a drop would go before, and marks the spot.</summary>
    private int DropPosition(DragEventArgs e)
    {
        ClearDropMarks();
        if (ItemAt(e.OriginalSource) is not { DataContext: PageItem item } container)
        {
            if (_pages.Count > 0) _pages[^1].DropMark = DropMark.Below;
            return _pages.Count;
        }
        bool above = e.GetPosition(container).Y < container.ActualHeight / 2;
        item.DropMark = above ? DropMark.Above : DropMark.Below;
        return _pages.IndexOf(item) + (above ? 0 : 1);
    }

    private void ClearDropMarks()
    {
        foreach (var page in _pages) page.DropMark = DropMark.None;
    }

    private void PagesList_DragOver(object sender, DragEventArgs e)
    {
        bool pages = e.Data.GetDataPresent(PagesFormat);
        e.Effects = pages ? DragDropEffects.Move : PdfsIn(e.Data).Count > 0 ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
        if (e.Effects == DragDropEffects.None) return;
        DropPosition(e);
        if (FindScroller(PagesList) is not { } scroller) return;
        double y = e.GetPosition(PagesList).Y;
        if (y < 40) scroller.ScrollToVerticalOffset(scroller.VerticalOffset - 14);
        else if (y > PagesList.ActualHeight - 40) scroller.ScrollToVerticalOffset(scroller.VerticalOffset + 14);
    }

    private static ScrollViewer? FindScroller(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if ((child as ScrollViewer ?? FindScroller(child)) is { } found) return found;
        }
        return null;
    }

    private void PagesList_DragLeave(object sender, DragEventArgs e) => ClearDropMarks();

    private void PagesList_Drop(object sender, DragEventArgs e)
    {
        int at = DropPosition(e);
        ClearDropMarks();
        e.Handled = true;
        if (e.Data.GetDataPresent(PagesFormat)) MoveSelected(at);
        else if (PdfsIn(e.Data) is { Count: > 0 } files) InsertFiles(files, at);
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = PdfsIn(e.Data).Count > 0 ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        if (PdfsIn(e.Data) is { Count: > 0 } files) OpenFiles(files);
    }

    // ---- Keyboard ----

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        bool typing = Keyboard.FocusedElement is TextBox;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        Action? action = (Keyboard.Modifiers, key) switch
        {
            (ModifierKeys.Control, Key.O) => () => Open_Click(this, e),
            (ModifierKeys.Control, Key.S) => () => Save(),
            (ModifierKeys.Control | ModifierKeys.Shift, Key.S) => () => SaveAs(),
            (ModifierKeys.Control, Key.Z) when !typing => () => Undo_Click(this, e),
            (ModifierKeys.Control, Key.Y) when !typing => () => Redo_Click(this, e),
            (ModifierKeys.Control, Key.OemPlus or Key.Add) => () => Zoom(1.25),
            (ModifierKeys.Control, Key.OemMinus or Key.Subtract) => () => Zoom(0.8),
            (ModifierKeys.Control, Key.D0 or Key.NumPad0) => FitPage,
            (ModifierKeys.Alt, Key.Up) when !typing => () => MoveUp_Click(this, e),
            (ModifierKeys.Alt, Key.Down) when !typing => () => MoveDown_Click(this, e),
            (ModifierKeys.None, Key.Delete) when !typing && _selected.Count > 0 => DeleteShapes,
            (ModifierKeys.Control, Key.D) when !typing && _selected.Count > 0 => DuplicateShapes,
            (ModifierKeys.None or ModifierKeys.Shift, Key.Left or Key.Right or Key.Up or Key.Down) when _selected.Count > 0 && Overlay.IsKeyboardFocused => () => Nudge(key),
            (ModifierKeys.None, Key.Delete) when !typing && PagesList.IsKeyboardFocusWithin => () => Delete_Click(this, e),
            (ModifierKeys.None, Key.Escape) when _editor is not null => CancelEditing,
            (ModifierKeys.None, Key.Escape) when _drag is not null => CancelDrag,
            (ModifierKeys.None, Key.Escape) when !typing && _selected.Count > 0 => ClearSelection,
            (ModifierKeys.None, Key.Escape) when !typing => () => SelectTool.IsChecked = true,
            _ => null,
        };
        if (action is null) return;
        e.Handled = true;
        action();
    }
}
