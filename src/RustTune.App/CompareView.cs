using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace RustTune.App;

/// <summary>
/// "Before | after" picture with a draggable divider. Both halves live in one file (before on top, after below),
/// so they are decoded together and can never drift apart. A still of the same layout is shown first and stays
/// if Windows cannot play the video.
/// </summary>
public sealed class CompareView : FrameworkElement
{
    public static readonly DependencyProperty SplitProperty = DependencyProperty.Register(nameof(Split), typeof(double), typeof(CompareView),
        new FrameworkPropertyMetadata(0.5, FrameworkPropertyMetadataOptions.AffectsRender, null, (_, v) => Math.Clamp((double)v, 0, 1)));

    public double Split { get => (double)GetValue(SplitProperty); set => SetValue(SplitProperty, value); }
    public string Before { get; set; } = "";
    public string After { get; set; } = "";

    private readonly MediaPlayer _player = new() { IsMuted = true, ScrubbingEnabled = false };
    private readonly DispatcherTimer _reveal = new() { Interval = TimeSpan.FromMilliseconds(160) };
    private readonly Brush _videoTop, _videoBottom;
    private Brush? _stillTop, _stillBottom;
    private bool _videoReady;

    private static readonly Typeface Face = new(new FontFamily("Bahnschrift, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.SemiCondensed);
    private static readonly Brush Plate = Frozen(Color.FromArgb(0xD0, 0x15, 0x13, 0x11)), Bone = Frozen(Color.FromRgb(0xE6, 0xDD, 0xD3)), Back = Frozen(Color.FromRgb(0x0F, 0x0D, 0x0C));

    public CompareView()
    {
        ClipToBounds = true;
        Focusable = true;
        FocusVisualStyle = (Style)Application.Current.FindResource("Focus");
        Cursor = Cursors.SizeWE;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        var video = new VideoDrawing { Player = _player, Rect = new Rect(0, 0, 16, 18) };
        _videoTop = Half(new DrawingBrush(video), top: true);
        _videoBottom = Half(new DrawingBrush(video), top: false);
        _player.MediaOpened += (_, _) => { _player.Play(); _reveal.Start(); };
        _player.MediaEnded += (_, _) => { _player.Position = TimeSpan.Zero; _player.Play(); };
        _player.MediaFailed += (_, e) => { _videoReady = false; App.Log(e.ErrorException); InvalidateVisual(); };
        _reveal.Tick += (_, _) => { _reveal.Stop(); _videoReady = true; InvalidateVisual(); };
        IsVisibleChanged += (_, _) => { if (IsVisible) _player.Play(); else _player.Pause(); };
    }

    public void Show(string? id, string before, string after)
    {
        Before = before;
        After = after;
        _reveal.Stop();
        _videoReady = false;
        _player.Close();
        _stillTop = _stillBottom = null;
        if (id is not null && Clips.Still(id) is { } still)
        {
            _stillTop = Half(new ImageBrush(still), top: true);
            _stillBottom = Half(new ImageBrush(still), top: false);
            try { if (Clips.VideoFile(id) is { } file) _player.Open(new Uri(file)); }
            catch (Exception ex) { App.Log(ex); } // the still stays on screen
        }
        AutomationProperties.SetName(this, $"{before} | {after}");
        InvalidateVisual();
    }

    /// <summary>One slow pass of the divider, so it is obvious that it moves.</summary>
    public void Sweep()
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        var a = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        var ease = new SineEase { EasingMode = EasingMode.EaseInOut };
        a.KeyFrames.Add(new EasingDoubleKeyFrame(0.5, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(500))));
        a.KeyFrames.Add(new EasingDoubleKeyFrame(0.22, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1500)), ease));
        a.KeyFrames.Add(new EasingDoubleKeyFrame(0.78, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(3100)), ease));
        a.KeyFrames.Add(new EasingDoubleKeyFrame(0.5, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(4100)), ease));
        BeginAnimation(SplitProperty, a);
    }

    private void SetSplit(double v) { BeginAnimation(SplitProperty, null); Split = v; }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { Focus(); CaptureMouse(); SetSplit(e.GetPosition(this).X / ActualWidth); }
    protected override void OnMouseMove(MouseEventArgs e) { if (IsMouseCaptured) SetSplit(e.GetPosition(this).X / ActualWidth); }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => ReleaseMouseCapture();
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key is Key.Left or Key.Right) { SetSplit(Split + (e.Key == Key.Left ? -0.05 : 0.05)); e.Handled = true; }
    }

    protected override Size MeasureOverride(Size available)
    {
        double w = double.IsInfinity(available.Width) ? 640 : available.Width, h = w * 9 / 16;
        if (h > available.Height) { h = available.Height; w = h * 16 / 9; }
        return new Size(w, h);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var full = new Rect(0, 0, ActualWidth, ActualHeight);
        dc.DrawRectangle(Back, null, full);
        if (_stillTop is null) return;
        double x = Math.Round(ActualWidth * Split);
        dc.DrawRectangle(_videoReady ? _videoBottom : _stillBottom, null, full);
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, x, ActualHeight)));
        dc.DrawRectangle(_videoReady ? _videoTop : _stillTop, null, full);
        Label(dc, Before, 12);
        dc.Pop();
        dc.PushClip(new RectangleGeometry(new Rect(x, 0, Math.Max(0, ActualWidth - x), ActualHeight)));
        var a = Text(After, 14);
        Label(dc, After, ActualWidth - a.Width - 30);
        dc.Pop();

        dc.DrawRectangle(Bone, null, new Rect(x - 1, 0, 2, ActualHeight));
        double y = Math.Round(ActualHeight / 2);
        dc.DrawRectangle(Bone, null, new Rect(x - 5, y - 17, 10, 34));
        dc.DrawRectangle(Back, null, new Rect(x - 2, y - 8, 1, 16));
        dc.DrawRectangle(Back, null, new Rect(x + 1, y - 8, 1, 16));
    }

    private void Label(DrawingContext dc, string s, double x)
    {
        var t = Text(s, 14);
        dc.DrawRectangle(Plate, null, new Rect(x, 12, t.Width + 18, t.Height + 9));
        dc.DrawText(t, new Point(x + 9, 16));
    }

    private FormattedText Text(string s, double size) =>
        new(s, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Face, size, Bone, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private static Brush Half(TileBrush b, bool top)
    {
        b.ViewboxUnits = BrushMappingMode.RelativeToBoundingBox;
        b.Viewbox = new Rect(0, top ? 0 : 0.5, 1, 0.5);
        b.Stretch = Stretch.Fill;
        return b;
    }

    private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
}

/// <summary>Comparison clips built into the program. MediaPlayer needs a real file, so a clip is unpacked on first use.</summary>
public static class Clips
{
    private static Stream? Open(string name) => typeof(Clips).Assembly.GetManifestResourceStream("clips/" + name);

    public static bool Has(string id) => typeof(Clips).Assembly.GetManifestResourceInfo("clips/" + id + ".jpg") is not null;

    public static BitmapSource? Still(string id)
    {
        using var s = Open(id + ".jpg");
        if (s is null) return null;
        var b = new BitmapImage();
        b.BeginInit();
        b.CacheOption = BitmapCacheOption.OnLoad;
        b.StreamSource = s;
        b.EndInit();
        b.Freeze();
        return b;
    }

    public static string? VideoFile(string id)
    {
        using var s = Open(id + ".mp4");
        if (s is null) return null;
        string dir = Path.Combine(Core.AppPaths.DataRoot, "clips");
        string file = Path.Combine(dir, id + ".mp4");
        if (File.Exists(file) && new FileInfo(file).Length == s.Length) return file;
        Directory.CreateDirectory(dir);
        using (var f = File.Create(file + ".part")) s.CopyTo(f);
        File.Move(file + ".part", file, overwrite: true);
        return file;
    }
}
