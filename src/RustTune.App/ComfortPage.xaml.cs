using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using RustTune.Core;

namespace RustTune.App;

/// <summary>Switches that change comfort, not FPS.</summary>
public partial class ComfortPage : UserControl
{
    public sealed record Item(Tweak Tweak, string Header, string Title, string What, string Notice, string Note, string Tech, bool IsOn, bool Available)
    {
        public bool HasHeader => Header != "";
        public bool HasNote => Note != "";
        public double TextOpacity => Available ? 1 : 0.5;
    }

    public event Action<Tweak, bool>? Toggled;
    public event Action? UndoAsked;

    public ComfortPage() => InitializeComponent();

    public void Refresh(bool ru, CfgFile? cfg, Tuner? tuner)
    {
        string T(string r, string e) => ru ? r : e;
        Title.Text = T("Удобство", "Comfort");
        Intro.Text = T("Скрытые настройки и мелочи, которые мешают в игре. FPS они не прибавляют, поэтому в готовые наборы не входят.",
                       "Hidden settings and small annoyances. They add no FPS, so they are not part of the presets.");
        Undo.Content = T("Вернуть как было", "Undo everything");

        bool ok = cfg is not null && tuner is not null;
        var items = new List<Item>();
        foreach (var (cat, name) in ComfortCatalog.Categories)
        {
            string header = name.Get(ru);
            foreach (var t in ComfortCatalog.All.Where(t => t.Category == cat))
            {
                bool exists = ok && Tuner.Present(cfg!, t).Count > 0;
                string note = exists && tuner!.IsPending(t) ? T("после выхода из игры", "after you quit the game")
                    : ok && !exists ? T("нет в вашей версии Rust", "not in your version of Rust") : "";
                items.Add(new(t, header, t.Title.Get(ru), t.What.Get(ru), t.Notice.Get(ru), note,
                    string.Join("\n", t.Settings.Select(s => $"{s.Key} {s.On}")), exists && tuner!.IsOn(cfg!, t), exists));
                header = "";
            }
        }
        double offset = Scroll.VerticalOffset;
        Rows.ItemsSource = items;
        Scroll.ScrollToVerticalOffset(offset);
        Undo.IsEnabled = ok && (tuner!.UndoAllChanges(cfg!, comfort: true).Count > 0 || tuner.Journal.Pending.Keys.Any(ComfortCatalog.Owns));
    }

    private void Switch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton { DataContext: Item item } b) Toggled?.Invoke(item.Tweak, b.IsChecked == true);
    }

    private void Undo_Click(object sender, RoutedEventArgs e) => UndoAsked?.Invoke();
}
