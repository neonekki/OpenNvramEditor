using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace NvramEditor;

/// <summary>The faint drifting web behind the OLED theme. It moves only while the window is active.</summary>
public sealed class Web : FrameworkElement
{
    private const double LinkDistance = 140;
    private const double AreaPerDot = 22000;
    private const int MaxDots = 90;

    private static readonly Brush DotBrush = White(0.14);
    private static readonly Pen[] LinkPens = Enumerable.Range(1, 18).Select(alpha =>
    {
        var pen = new Pen(White(alpha / 255.0), 1);
        pen.Freeze();
        return pen;
    }).ToArray();

    private readonly List<(Point At, Vector Speed)> _dots = [];
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(33) };
    private long _lastTick;

    public Web()
    {
        IsHitTestVisible = false;
        _timer.Tick += (_, _) => Move();
        Loaded += (_, _) =>
        {
            var window = Window.GetWindow(this);
            window.Activated += (_, _) => UpdateTimer();
            window.Deactivated += (_, _) => UpdateTimer();
            window.StateChanged += (_, _) => UpdateTimer();
            IsVisibleChanged += (_, _) => UpdateTimer();
            SystemParameters.StaticPropertyChanged += (_, _) => UpdateTimer();
            UpdateTimer();
        };
    }

    private void UpdateTimer()
    {
        var run = IsVisible && SystemParameters.ClientAreaAnimation
            && Window.GetWindow(this) is { IsActive: true, WindowState: not WindowState.Minimized };
        if (run == _timer.IsEnabled) return;
        _lastTick = Stopwatch.GetTimestamp();
        _timer.IsEnabled = run;
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        var count = Math.Min(MaxDots, (int)Math.Round(ActualWidth * ActualHeight / AreaPerDot));
        if (_dots.Count > count) _dots.RemoveRange(count, _dots.Count - count);
        for (var i = 0; i < _dots.Count; i++)
            _dots[i] = (Clamp(_dots[i].At), _dots[i].Speed);
        while (_dots.Count < count)
        {
            var angle = Random.Shared.NextDouble() * Math.Tau;
            var speed = 8 + Random.Shared.NextDouble() * 4;
            _dots.Add((new Point(Random.Shared.NextDouble() * ActualWidth, Random.Shared.NextDouble() * ActualHeight),
                new Vector(Math.Cos(angle) * speed, Math.Sin(angle) * speed)));
        }
        InvalidateVisual();
    }

    private void Move()
    {
        var seconds = Math.Min(0.1, Stopwatch.GetElapsedTime(_lastTick).TotalSeconds);
        _lastTick = Stopwatch.GetTimestamp();
        for (var i = 0; i < _dots.Count; i++)
        {
            var (at, speed) = _dots[i];
            var next = at + speed * seconds;
            if (next.X < 0 || next.X > ActualWidth) speed.X = -speed.X;
            if (next.Y < 0 || next.Y > ActualHeight) speed.Y = -speed.Y;
            _dots[i] = (Clamp(next), speed);
        }
        InvalidateVisual();
    }

    private Point Clamp(Point p) => new(Math.Clamp(p.X, 0, ActualWidth), Math.Clamp(p.Y, 0, ActualHeight));

    protected override void OnRender(DrawingContext dc)
    {
        var links = new StreamGeometry[LinkPens.Length];
        var open = new StreamGeometryContext[LinkPens.Length];
        for (var i = 0; i < _dots.Count; i++)
        {
            for (var j = i + 1; j < _dots.Count; j++)
            {
                var distance = (_dots[i].At - _dots[j].At).Length;
                if (distance >= LinkDistance) continue;
                var n = (int)((1 - distance / LinkDistance) * (LinkPens.Length - 1));
                if (links[n] is null) open[n] = (links[n] = new StreamGeometry()).Open();
                open[n].BeginFigure(_dots[i].At, false, false);
                open[n].LineTo(_dots[j].At, true, false);
            }
            dc.DrawEllipse(DotBrush, null, _dots[i].At, 1.2, 1.2);
        }
        for (var n = 0; n < links.Length; n++)
            if (links[n] is not null) { open[n].Close(); links[n].Freeze(); dc.DrawGeometry(null, LinkPens[n], links[n]); }
    }

    private static SolidColorBrush White(double opacity)
    {
        var brush = new SolidColorBrush(Color.FromArgb((byte)Math.Round(opacity * 255), 255, 255, 255));
        brush.Freeze();
        return brush;
    }
}
