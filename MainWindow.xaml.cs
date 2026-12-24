using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.VisualBasic.FileIO;
using Microsoft.Win32;
namespace Collection;

public partial class MainWindow : Window
{
    static readonly string Db = Path.Combine(Item.Root, "catalog.json");
    List<Item> items = new(), result = new();
    readonly Dictionary<string, HashSet<string>> selected = new();   // "" = теги
    readonly Dictionary<string, (double? Min, double? Max)> ranges = new();
    readonly Dictionary<string, Item[]> sorted = new();
    HashSet<string> numeric = new(), categories = new();
    Item? current; bool desc, busy; int columns = 4;

    public MainWindow()
    {
        InitializeComponent();
        Directory.CreateDirectory(Item.Photos);
        try { if (File.Exists(Db)) items = JsonSerializer.Deserialize<List<Item>>(File.ReadAllText(Db))!; }
        catch (Exception e) { MessageBox.Show("Каталог не прочитан, копия: catalog.bak\n" + e.Message); File.Copy(Db, Db + ".bak", true); }
        Reindex();
    }
    void Save()
    {
        File.WriteAllText(Db + ".tmp", JsonSerializer.Serialize(items));
        File.Move(Db + ".tmp", Db, true);
    }
    static bool Num(string s, out double v) => double.TryParse(s.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v);

    void Reindex()
    {
        var names = items.SelectMany(i => i.Attrs.Keys).Distinct().ToList();
        numeric = names.Where(n => items.All(i => !i.Attrs.TryGetValue(n, out var v) || Num(v, out _))).ToHashSet();
        categories = names.Where(n => !numeric.Contains(n) && items.Where(i => i.Attrs.ContainsKey(n)).Select(i => i.Attrs[n]).Distinct().Take(201).Count() <= 200).ToHashSet();
        foreach (var i in items) i.Search = string.Join(' ', i.Tags.Concat(i.Attrs.Values).Prepend(i.Title));
        foreach (var k in selected.Keys.Where(k => k != "" && !categories.Contains(k)).ToList()) selected.Remove(k);
        foreach (var k in ranges.Keys.Where(k => !numeric.Contains(k)).ToList()) ranges.Remove(k);
        sorted.Clear();
        var key = Sort.SelectedItem as string ?? "Название";
        busy = true;
        Sort.ItemsSource = names.Prepend("Дата добавления").Prepend("Название").ToList();
        Sort.SelectedItem = Sort.Items.Contains(key) ? key : "Название";
        busy = false;
        Apply();
    }
    // Порядок кэшируется, поэтому фильтры не сортируют заново
    Item[] Order(string key)
    {
        if (sorted.TryGetValue(key, out var a)) return a;
        var text = StringComparer.CurrentCultureIgnoreCase;
        a = key == "Название" ? items.OrderBy(i => i.Title, text).ToArray()
          : key == "Дата добавления" ? items.OrderBy(i => i.Created).ToArray()
          : numeric.Contains(key) ? items.OrderBy(i => i.Attrs.TryGetValue(key, out var s) && Num(s, out var v) ? v : double.MaxValue).ToArray()
          : items.OrderBy(i => !i.Attrs.ContainsKey(key)).ThenBy(i => i.Attrs.GetValueOrDefault(key), text).ToArray();
        return sorted[key] = a;
    }
    static IEnumerable<string> Values(Item i, string f) =>
        f == "" ? i.Tags : i.Attrs.TryGetValue(f, out var v) ? new[] { v } : Array.Empty<string>();

    // Один проход: счётчики группы не учитывают её собственный выбор
    void Apply()
    {
        var words = Query.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var counts = categories.Prepend("").ToDictionary(f => f, _ => new Dictionary<string, int>());
        var active = selected.Where(p => p.Value.Count > 0).ToArray();
        void Count(Item i, string f) { foreach (var v in Values(i, f)) counts[f][v] = counts[f].GetValueOrDefault(v) + 1; }
        result = new();
        foreach (var i in Order((string)Sort.SelectedItem))
        {
            if (!words.All(w => i.Search.Contains(w, StringComparison.CurrentCultureIgnoreCase))) continue;
            if (!ranges.All(r => i.Attrs.TryGetValue(r.Key, out var s) && Num(s, out var v) && !(v < r.Value.Min) && !(v > r.Value.Max))) continue;
            string? miss = null; var failed = 0;
            foreach (var p in active)
                if (!Values(i, p.Key).Any(p.Value.Contains)) { miss = p.Key; failed++; }
            if (failed == 0) { result.Add(i); foreach (var f in counts.Keys) Count(i, f); }
            else if (failed == 1) Count(i, miss!);
        }
        if (desc) result.Reverse();
        Stat.Text = $"{result.Count} из {items.Count}";
        Layout_();
        DrawFacets(counts);
    }
    // Строки по N карточек: стандартная виртуализация списка создаёт только видимые
    void Layout_() => Rows.ItemsSource = result.Chunk(columns).ToList();
    void OnResize(object s, SizeChangedEventArgs e)
    {
        var n = Math.Max(1, (int)((Rows.ActualWidth - 24) / 212));
        if (n != columns) { columns = n; Layout_(); }
    }
    void DrawFacets(Dictionary<string, Dictionary<string, int>> counts)
    {
        var closed = Facets.Children.OfType<Expander>().Where(x => !x.IsExpanded).Select(x => (string)x.Tag).ToHashSet();
        Facets.Children.Clear();
        var reset = new Button { Content = "Сбросить фильтры" };
        reset.Click += (_, _) => { selected.Clear(); ranges.Clear(); Query.Text = ""; Apply(); };
        Facets.Children.Add(reset);
        StackPanel Group(string tag, string title)
        {
            var p = new StackPanel();
            Facets.Children.Add(new Expander { Tag = tag, Header = new TextBlock { Text = title, FontWeight = FontWeights.SemiBold }, Content = p, IsExpanded = !closed.Contains(tag), Margin = new(0, 12, 0, 0) });
            return p;
        }
        foreach (var (f, c) in counts)
        {
            var set = selected.TryGetValue(f, out var s) ? s : selected[f] = new();
            var values = c.Keys.Union(set).OrderByDescending(set.Contains).ThenByDescending(v => c.GetValueOrDefault(v)).Take(15).ToList();
            if (values.Count == 0) continue;
            var panel = Group("c:" + f, f == "" ? "Теги" : f);
            foreach (var v in values)
            {
                var box = new CheckBox { Content = new TextBlock { Text = $"{v}  ({c.GetValueOrDefault(v)})" }, IsChecked = set.Contains(v), Margin = new(0, 4, 0, 0) };
                box.Click += (_, _) => { if (box.IsChecked == true) set.Add(v); else set.Remove(v); Apply(); };
                panel.Children.Add(box);
            }
        }
        foreach (var name in numeric)
        {
            var r = ranges.GetValueOrDefault(name);
            var panel = Group("n:" + name, name + " (от и до, Enter)");
            var min = new TextBox { Text = r.Min?.ToString(), Margin = new(0, 4, 0, 0) };
            var max = new TextBox { Text = r.Max?.ToString(), Margin = new(0, 4, 0, 0) };
            panel.Children.Add(min); panel.Children.Add(max);
            void Enter(object s, System.Windows.Input.KeyEventArgs e)
            {
                if (e.Key != System.Windows.Input.Key.Enter) return;
                double? a = Num(min.Text, out var x) ? x : null, b = Num(max.Text, out var y) ? y : null;
                if (a == null && b == null) ranges.Remove(name); else ranges[name] = (a, b);
                Apply();
            }
            min.KeyDown += Enter; max.KeyDown += Enter;
        }
    }
    void OnQuery(object s, TextChangedEventArgs e) { if (IsLoaded) Apply(); }
    void OnSort(object s, SelectionChangedEventArgs e) { if (!busy && Sort.SelectedItem != null) Apply(); }
    void OnDir(object s, RoutedEventArgs e) { desc = !desc; Dir.Content = desc ? "По убыванию" : "По возрастанию"; Apply(); }

    void Show(Item i)
    {
        current = i;
        TitleBox.Text = i.Title; TagsBox.Text = i.TagLine;
        AttrsBox.Text = string.Join(Environment.NewLine, i.Attrs.Select(a => $"{a.Key}: {a.Value}"));
        try { Full.Source = i.Photo == null ? null : Item.Read(i.Photo, 1400); } catch { Full.Source = null; }
        Viewer.Visibility = Visibility.Visible;
    }
    void Step(int d)
    {
        if (result.Count == 0) return;
        Show(result[(result.IndexOf(current!) + d + result.Count) % result.Count]);
    }
    void OnOpen(object s, RoutedEventArgs e) => Show((Item)((Button)s).DataContext);
    void OnAdd(object s, RoutedEventArgs e) => Show(new Item());
    void OnPrev(object s, RoutedEventArgs e) => Step(-1);
    void OnNext(object s, RoutedEventArgs e) => Step(1);
    void OnClose(object s, RoutedEventArgs e) => Viewer.Visibility = Visibility.Collapsed;
    static List<string> Split(string s, char c) => s.Split(c, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
    void Read()
    {
        current!.Title = TitleBox.Text.Trim();
        current.Tags = Split(TagsBox.Text, ',').Distinct().ToList();
        current.Attrs = new();
        foreach (var p in Split(AttrsBox.Text, '\n').Select(l => l.Split(':', 2, StringSplitOptions.TrimEntries)))
            if (p.Length == 2 && p[0] != "" && p[1] != "") current.Attrs[p[0]] = p[1];
        if (!items.Contains(current)) items.Add(current);
    }
    void OnSave(object s, RoutedEventArgs e) { Read(); Save(); Reindex(); Viewer.Visibility = Visibility.Collapsed; }
    void OnPhoto(object s, RoutedEventArgs e)
    {
        var d = new OpenFileDialog { Filter = "Фото|*.jpg;*.jpeg;*.png;*.bmp;*.gif" };
        if (d.ShowDialog() != true) return;
        current!.SetPhoto(d.FileName); Read(); Save(); Reindex(); Show(current);
    }
    void OnDelete(object s, RoutedEventArgs e)
    {
        if (MessageBox.Show("Удалить предмет?", Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        items.Remove(current!); Save(); Reindex(); Viewer.Visibility = Visibility.Collapsed;
    }
    void OnWipe(object s, RoutedEventArgs e)
    {
        if (MessageBox.Show("Удалить весь каталог?", Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        items.Clear(); Save(); Reindex();
    }
    void OnDemo(object s, RoutedEventArgs e)
    {
        var r = new Random();
        string Pick(params string[] a) => a[r.Next(a.Length)];
        items.AddRange(Enumerable.Range(1, 30000).Select(n => new Item
        {
            Title = $"{Pick("Марка", "Монета", "Открытка", "Значок")} №{n:D5}",
            Tags = new() { Pick("редкое", "обмен", "подарок", "винтаж") },
            Attrs = new() { ["Страна"] = Pick("Эстония", "Латвия", "Финляндия", "СССР"), ["Год"] = r.Next(1900, 2026).ToString(), ["Цена"] = r.Next(1, 500).ToString() },
            Created = DateTime.Now.AddMinutes(-n)
        }));
        Save(); Reindex();
    }
    void OnImport(object s, RoutedEventArgs e)
    {
        var d = new OpenFileDialog { Multiselect = true, Filter = "Каталог и фото|*.json;*.csv;*.jpg;*.jpeg;*.png;*.bmp;*.gif" };
        if (d.ShowDialog() != true) return;
        var byId = items.ToDictionary(i => i.Id);
        foreach (var file in d.FileNames)
        {
            try
            {
                var ext = Path.GetExtension(file).ToLowerInvariant();
                if (ext == ".json")
                {
                    var folder = Path.ChangeExtension(file, null) + "_photos";
                    foreach (var i in JsonSerializer.Deserialize<List<Item>>(File.ReadAllText(file))!)
                    {
                        if (i.Photo != null)
                        {
                            i.Photo = Path.GetFileName(i.Photo);
                            var from = Path.Combine(folder, i.Photo);
                            if (File.Exists(from)) File.Copy(from, Path.Combine(Item.Photos, i.Photo), true);
                        }
                        byId[i.Id] = i;
                    }
                }
                else if (ext == ".csv") foreach (var i in ReadCsv(file)) { if (byId.TryGetValue(i.Id, out var old)) i.Photo = old.Photo; byId[i.Id] = i; }
                else { var i = new Item { Title = Path.GetFileNameWithoutExtension(file) }; i.SetPhoto(file); byId[i.Id] = i; }
            }
            catch (Exception x) { MessageBox.Show($"Не импортирован {Path.GetFileName(file)}: {x.Message}"); }
        }
        items = byId.Values.ToList(); Save(); Reindex();
    }
    static IEnumerable<Item> ReadCsv(string file)
    {
        var first = File.ReadLines(file).First();
        using var p = new TextFieldParser(file, Encoding.UTF8) { HasFieldsEnclosedInQuotes = true };
        p.SetDelimiters(first.Split(';').Length > first.Split(',').Length ? ";" : ",");
        var head = p.ReadFields()!;
        while (!p.EndOfData)
        {
            var row = p.ReadFields()!; var i = new Item();
            for (var n = 0; n < Math.Min(head.Length, row.Length); n++)
            {
                var v = row[n];
                if (v == "") continue;
                switch (head[n])
                {
                    case "id": i.Id = v; break;
                    case "title": i.Title = v; break;
                    case "tags": i.Tags = Split(v, ';'); break;
                    case "created": if (DateTime.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var t)) i.Created = t; break;
                    default: i.Attrs[head[n]] = v; break;
                }
            }
            yield return i;
        }
    }
    void OnExport(object s, RoutedEventArgs e)
    {
        var d = new SaveFileDialog { FileName = "collection", Filter = "JSON с фото|*.json|CSV|*.csv" };
        if (d.ShowDialog() != true) return;
        try
        {
            if (d.FilterIndex == 1)
            {
                File.WriteAllText(d.FileName, JsonSerializer.Serialize(result));
                var folder = Path.ChangeExtension(d.FileName, null) + "_photos";
                Directory.CreateDirectory(folder);
                foreach (var i in result.Where(i => i.Photo != null)) File.Copy(Path.Combine(Item.Photos, i.Photo!), Path.Combine(folder, i.Photo!), true);
            }
            else
            {
                var keys = result.SelectMany(i => i.Attrs.Keys).Distinct().ToArray();
                static string Line(IEnumerable<string> c) => string.Join(",", c.Select(v => "\"" + v.Replace("\"", "\"\"") + "\""));
                var rows = result.Select(i => Line(new[] { i.Id, i.Title, string.Join(';', i.Tags), i.Created.ToString("O") }.Concat(keys.Select(k => i.Attrs.GetValueOrDefault(k, "")))));
                File.WriteAllLines(d.FileName, rows.Prepend(Line(new[] { "id", "title", "tags", "created" }.Concat(keys))), new UTF8Encoding(true));
            }
        }
        catch (Exception x) { MessageBox.Show("Экспорт не выполнен: " + x.Message); }
    }
}
