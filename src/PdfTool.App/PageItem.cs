using System.ComponentModel;
using System.Windows.Media;
using PdfTool.Core;

namespace PdfTool.App;

public enum DropMark { None, Above, Below }

/// <summary>A page in the list on the left. Its picture is only drawn once it scrolls into view.</summary>
public sealed class PageItem(Guid id, Func<Guid, Task<RenderedPage?>> render) : INotifyPropertyChanged
{
    private int _number;
    private DropMark _dropMark;
    private ImageSource? _image;
    private bool _loading;

    public event PropertyChangedEventHandler? PropertyChanged;

    public Guid Id => id;
    public string Label => $"Page {Number}";

    public int Number
    {
        get => _number;
        set { if (_number != value) { _number = value; Changed(nameof(Number)); Changed(nameof(Label)); } }
    }

    public DropMark DropMark
    {
        get => _dropMark;
        set { if (_dropMark != value) { _dropMark = value; Changed(nameof(DropMark)); } }
    }

    public ImageSource? Image
    {
        get
        {
            if (_image is null && !_loading) _ = LoadAsync();
            return _image;
        }
    }

    private async Task LoadAsync()
    {
        _loading = true;
        try
        {
            // Null means the document changed while drawing. Try again with the new one.
            for (int attempt = 0; attempt < 5 && _image is null; attempt++)
                _image = (await render(id))?.ToImage();
        }
        catch (PdfToolException) { return; } // leave the thumbnail blank, and don't retry a page that can't be drawn
        _loading = false;
        if (_image is not null) Changed(nameof(Image));
    }

    private void Changed(string name) => PropertyChanged?.Invoke(this, new(name));
}
