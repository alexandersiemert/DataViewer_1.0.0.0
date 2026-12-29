using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Input;
using System.Globalization;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Siemert.DataViewer.Core.Gps;

namespace Siemert.DataViewer.Desktop;

/// <summary>Independent viewer for an external GPS track; no online services or time synchronization.</summary>
internal sealed class GpsTrackWindow : Window
{
    private readonly Button _open = new() { Content = "GPX-Track öffnen" };
    private readonly ComboBox _mode = new() { ItemsSource = new[] { "2D – Draufsicht", "3D – Höhenprofil" }, SelectedIndex = 0 };
    private readonly Slider _rotation = new() { Minimum = 0, Maximum = 360, Value = 0, Width = 170 };
    private readonly Slider _tilt = new() { Minimum = 0, Maximum = 89, Value = 45, Width = 140 };
    private readonly TextBlock _status = new()
    {
        Text = "Externe GPS-Aufzeichnung öffnen (.gpx).",
        TextWrapping = TextWrapping.Wrap
    };
    private readonly GpsTrackPlot _plot = new();
    private readonly Button _reset = new() { Content = "Ansicht zurücksetzen" };
    private GpsTrack? _track;

    public GpsTrackWindow()
    {
        Title = "GPS-Track · Offline-Auswertung";
        Width = 850;
        Height = 650;
        MinWidth = 480;
        MinHeight = 370;

        var bar = new WrapPanel
        {
            Children =
            {
                _open, _mode, new TextBlock { Text = "Drehung", VerticalAlignment = VerticalAlignment.Center },
                _rotation, new TextBlock { Text = "Neigung", VerticalAlignment = VerticalAlignment.Center }, _tilt, _reset
            }
        };
        var grid = new Grid { Margin = new Thickness(12), RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        Grid.SetRow(_plot, 1);
        Grid.SetRow(_status, 2);
        grid.Children.Add(bar);
        grid.Children.Add(_plot);
        grid.Children.Add(_status);
        Content = grid;

        _open.Click += async (_, _) => await LoadAsync();
        _mode.SelectionChanged += (_, _) => UpdateView();
        _rotation.PropertyChanged += (_, args) =>
        {
            if (args.Property == Slider.ValueProperty) UpdateView();
        };
        _tilt.PropertyChanged += (_, args) =>
        {
            if (args.Property == Slider.ValueProperty) UpdateView();
        };
        _plot.OrbitChanged += (rotation, tilt) =>
        {
            _rotation.Value = rotation;
            if (_mode.SelectedIndex == 1) _tilt.Value = tilt;
        };
        _reset.Click += (_, _) =>
        {
            _rotation.Value = 0;
            _tilt.Value = 45;
            _plot.ResetViewport();
        };
        UpdateView();
    }

    private async Task LoadAsync()
    {
        _open.IsEnabled = false;
        try
        {
            IReadOnlyList<IStorageFile> files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "GPS-Track öffnen",
                AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType("GPS Exchange Format") { Patterns = ["*.gpx"] }]
            });
            if (files.Count == 0) return;

            await using Stream stream = await files[0].OpenReadAsync();
            GpsTrack track = await Task.Run(() => GpxTrackReader.ReadAsync(stream));
            _plot.Track = GpsProjection.Project(track);
            _track = track;
            _plot.ResetViewport();
            UpdateView();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
        {
            _status.Text = "GPX-Datei konnte nicht geöffnet werden: " + ex.Message;
        }
        finally
        {
            _open.IsEnabled = true;
        }
    }

    private void UpdateView()
    {
        bool threeD = _mode.SelectedIndex == 1;
        _tilt.IsEnabled = threeD;
        _plot.Rotation = _rotation.Value;
        _plot.Tilt = threeD ? _tilt.Value : 0;
        _plot.ThreeD = threeD;
        _plot.InvalidateVisual();

        if (_track is not { } track) return;
        GpsFix start = track.Segments[0][0];
        GpsFix end = track.Segments[^1][^1];
        _status.Text = $"{track.PointCount:N0} GPS-Punkte in {track.Segments.Count:N0} Segment(en). " +
            $"Start: {start.Latitude:F5}°, {start.Longitude:F5}°; Ende: {end.Latitude:F5}°, {end.Longitude:F5}°. " +
            "Lokale Projektion, keine Straßenkarte. Daten bleiben lokal. " +
            "Linke Maustaste: drehen/neigen; rechte: verschieben; Mausrad: zoomen. " +
            (threeD
                ? track.HasElevation
                    ? "3D-Höhe relativ zum ersten Höhenwert; fehlende Höhen erzeugen Lücken."
                    : "Keine GPS-Höhen vorhanden. 3D-Darstellung nicht möglich."
                : "2D-Draufsicht – alle GPS-Punkte.");
    }
}

internal sealed class GpsTrackPlot : Control
{
    private static readonly Pen RoutePen = new(new SolidColorBrush(Color.Parse("#1677CC")), 2);
    private static readonly IBrush PointBrush = new SolidColorBrush(Color.Parse("#1677CC"));
    private static readonly Pen GridPen = new(new SolidColorBrush(Color.Parse("#8090A0")), 0.6);
    private static readonly IBrush GridTextBrush = new SolidColorBrush(Color.Parse("#708090"));
    private double _zoom = 1;
    private Vector _pan;
    private Point? _dragStart;
    private bool _panning;
    public IReadOnlyList<IReadOnlyList<LocalGpsPoint>>? Track { get; set; }
    public double Rotation { get; set; }
    public double Tilt { get; set; }
    public bool ThreeD { get; set; }
    public event Action<double, double>? OrbitChanged;

    public GpsTrackPlot()
    {
        ClipToBounds = true;
        PointerPressed += (_, e) =>
        {
            var buttons = e.GetCurrentPoint(this).Properties;
            if (!buttons.IsLeftButtonPressed && !buttons.IsRightButtonPressed) return;
            _dragStart = e.GetPosition(this);
            _panning = buttons.IsRightButtonPressed;
            e.Pointer.Capture(this);
            e.Handled = true;
        };
        PointerMoved += (_, e) =>
        {
            if (_dragStart is not Point previous) return;
            Point current = e.GetPosition(this);
            Vector delta = current - previous;
            _dragStart = current;
            if (_panning)
                _pan += delta;
            else
            {
                Rotation = (Rotation + delta.X * 0.5 + 360000) % 360;
                if (ThreeD) Tilt = Math.Clamp(Tilt - delta.Y * 0.5, 0, 89);
                OrbitChanged?.Invoke(Rotation, Tilt);
            }
            InvalidateVisual();
            e.Handled = true;
        };
        PointerReleased += (_, e) =>
        {
            _dragStart = null;
            e.Pointer.Capture(null);
        };
        PointerCaptureLost += (_, _) => _dragStart = null;
        PointerWheelChanged += (_, e) =>
        {
            _zoom = Math.Clamp(_zoom * Math.Pow(1.2, e.Delta.Y), 0.25, 30);
            InvalidateVisual();
            e.Handled = true;
        };
    }

    public void ResetViewport()
    {
        _zoom = 1;
        _pan = default;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        // Transparent fill defines the whole control as an input hit target.
        context.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));
        if (Track is not { } track || Bounds.Width <= 36 || Bounds.Height <= 36) return;
        double a = Rotation * Math.PI / 180;
        double b = Tilt * Math.PI / 180;
        double ca = Math.Cos(a), sa = Math.Sin(a), cb = Math.Cos(b), sb = Math.Sin(b);
        double xMin = double.PositiveInfinity, yMin = double.PositiveInfinity;
        double xMax = double.NegativeInfinity, yMax = double.NegativeInfinity;
        foreach (var segment in track)
        {
            foreach (LocalGpsPoint point in segment)
            {
                if (Project(point) is not Point p) continue;
                xMin = Math.Min(xMin, p.X);
                xMax = Math.Max(xMax, p.X);
                yMin = Math.Min(yMin, p.Y);
                yMax = Math.Max(yMax, p.Y);
            }
        }
        if (!double.IsFinite(xMin)) return;

        const double padding = 28;
        double scale = _zoom * Math.Min((Bounds.Width - padding * 2) / Math.Max(1, xMax - xMin),
            (Bounds.Height - padding * 2) / Math.Max(1, yMax - yMin));
        if (scale <= 0) return;
        double centerX = xMin + (xMax - xMin) / 2;
        double centerY = yMin + (yMax - yMin) / 2;
        double screenX = Bounds.Width / 2 + _pan.X;
        double screenY = Bounds.Height / 2 + _pan.Y;

        Point Screen(Point point) => new(screenX + (point.X - centerX) * scale,
            screenY - (point.Y - centerY) * scale);

        double interval = NiceInterval(95 / scale);
        double gridStep = interval * scale;
        if (!ThreeD && gridStep >= 20)
        {
            // Grid follows local projected coordinates (rotated by the user).
            double zeroX = Screen(new(0, 0)).X;
            double zeroY = Screen(new(0, 0)).Y;
            for (double x = (zeroX % gridStep + gridStep) % gridStep; x < Bounds.Width; x += gridStep)
                context.DrawLine(GridPen, new(x, 0), new(x, Bounds.Height));
            for (double y = (zeroY % gridStep + gridStep) % gridStep; y < Bounds.Height; y += gridStep)
                context.DrawLine(GridPen, new(0, y), new(Bounds.Width, y));
        }

        foreach (var segment in track)
        {
            Point? previous = null;
            Point? latest = null;
            foreach (LocalGpsPoint local in segment)
            {
                if (Project(local) is not Point p)
                {
                    Flush();
                    previous = latest = null;
                    continue;
                }

                Point pixel = Screen(p);
                latest = pixel;
                if (previous is Point last)
                {
                    // Ignore subpixel movements while dragging, but flush each run's final point.
                    if (Math.Abs(last.X - pixel.X) + Math.Abs(last.Y - pixel.Y) < 1) continue;
                    context.DrawLine(RoutePen, last, pixel);
                }
                else
                    context.DrawEllipse(PointBrush, null, pixel, 2, 2);
                previous = pixel;
            }
            Flush();

            void Flush()
            {
                if (previous is Point last && latest is Point final && last != final)
                    context.DrawLine(RoutePen, last, final);
            }
        }

        // Orthographic equal-axis scale, valid both in the top-down and projected 3D view.
        Point scaleStart = new(12, Bounds.Height - 22);
        Point scaleEnd = new(scaleStart.X + gridStep, scaleStart.Y);
        context.DrawLine(GridPen, scaleStart, scaleEnd);
        context.DrawLine(GridPen, new(scaleStart.X, scaleStart.Y - 4), new(scaleStart.X, scaleStart.Y + 4));
        context.DrawLine(GridPen, new(scaleEnd.X, scaleEnd.Y - 4), new(scaleEnd.X, scaleEnd.Y + 4));
        Label(interval >= 1000 ? $"{interval / 1000:G} km" : $"{interval:G} m",
            new(scaleStart.X, scaleStart.Y - 20));

        if (!ThreeD)
        {
            Point compass = new(Bounds.Width - 37, 37);
            Point north = new(compass.X - 20 * sa, compass.Y - 20 * ca);
            Point east = new(compass.X + 20 * ca, compass.Y - 20 * sa);
            context.DrawLine(GridPen, compass, north);
            context.DrawLine(GridPen, compass, east);
            Label("N", new(north.X - 4, north.Y - 8));
            Label("O", new(east.X - 4, east.Y - 8));
        }

        Point? Project(LocalGpsPoint point)
        {
            if (ThreeD && !point.Up.HasValue) return null;
            double x = point.East * ca - point.North * sa;
            double y = point.East * sa + point.North * ca;
            return new(x, y * cb + (point.Up ?? 0) * sb);
        }

        void Label(string text, Point position) => context.DrawText(new FormattedText(text,
            CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, 12, GridTextBrush), position);
    }

    private static double NiceInterval(double target)
    {
        double power = Math.Pow(10, Math.Floor(Math.Log10(target)));
        double unit = target / power;
        return power * (unit >= 5 ? 5 : unit >= 2 ? 2 : 1);
    }
}
