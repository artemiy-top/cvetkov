using System.ComponentModel;
using System.IO;
using System.Text.Json.Serialization;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace Collection;

public class Item : INotifyPropertyChanged
{
    public static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Collection");
    public static readonly string Photos = Path.Combine(Root, "photos");
    static readonly Queue<Item> Cache = new();

    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "Без названия";
    public List<string> Tags { get; set; } = new();
    public Dictionary<string, string> Attrs { get; set; } = new();
    public string? Photo { get; set; }
    public DateTime Created { get; set; } = DateTime.Now;

    [JsonIgnore] public string Search = "";
    [JsonIgnore] public string TagLine => string.Join(", ", Tags);
    [JsonIgnore] public string Letter => Title.Length > 0 ? Title[..1] : "?";
    [JsonIgnore] public Brush Color => new SolidColorBrush((Color)ColorConverter.ConvertFromString(
        new[] { "#2F6F62", "#8A5A44", "#47618A", "#7A4E6D", "#9A7426" }[(Id.GetHashCode() & int.MaxValue) % 5]));

    ImageSource? thumb; bool loading;
    // Превью читается только когда карточка появилась на экране
    [JsonIgnore] public ImageSource? Thumb { get { if (thumb == null && !loading && Photo != null) Load(); return thumb; } }

    async void Load()
    {
        loading = true;
        var file = Photo!;
        try { thumb = await Task.Run(() => Read(file, 360)); } catch { return; }
        loading = false;
        Cache.Enqueue(this);
        if (Cache.Count > 300) Cache.Dequeue().thumb = null;
        Changed();
    }
    public static ImageSource Read(string name, int width)
    {
        var b = new BitmapImage();
        b.BeginInit();
        b.CacheOption = BitmapCacheOption.OnLoad;
        b.DecodePixelWidth = width;
        b.UriSource = new Uri(Path.Combine(Photos, name));
        b.EndInit();
        b.Freeze();
        return b;
    }
    void Changed() { PropertyChanged?.Invoke(this, new(nameof(Thumb))); }
    public void SetPhoto(string source)
    {
        var name = Guid.NewGuid().ToString("N") + Path.GetExtension(source);
        File.Copy(source, Path.Combine(Photos, name));
        Photo = name; thumb = null; loading = false;
    }
    public event PropertyChangedEventHandler? PropertyChanged;
}
