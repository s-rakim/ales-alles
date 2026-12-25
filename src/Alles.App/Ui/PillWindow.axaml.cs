using Alles.App.Platform;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;

namespace Alles.App.Ui;

public partial class PillWindow : Window
{
    // Declared first: the properties below use these as defaults.
    static readonly IBrush DarkInk = Brush.Parse("#0B211C"), LightInk = Brush.Parse("#F6FBF9");
    static readonly IBrush DarkHover = Brush.Parse("#1A0B211C"), LightHover = Brush.Parse("#29FFFFFF");

    public static readonly Thickness GlassMargin = new(LiquidGlass.Shadow);
    public static readonly StyledProperty<IBrush> InkProperty = AvaloniaProperty.Register<PillWindow, IBrush>(nameof(Ink), DarkInk);
    public static readonly StyledProperty<IBrush> HoverProperty = AvaloniaProperty.Register<PillWindow, IBrush>(nameof(Hover), DarkHover);

    const double FullLevel = 0.84;
    static readonly TimeSpan Smooth = TimeSpan.FromMilliseconds(16), Calm = TimeSpan.FromMilliseconds(33);

    readonly IPlatform? _platform;
    readonly Host? _host;
    readonly DispatcherTimer _frames = new(DispatcherPriority.Render) { Interval = Smooth };
    ScreenBehind? _behind;
    bool _overDark, _still;
    PixelPoint _grabbedAt, _origin;
    bool _dragging;

    /// <summary>Text and icon colour, chosen to stand out from whatever is behind the glass.</summary>
    public IBrush Ink { get => GetValue(InkProperty); set => SetValue(InkProperty, value); }
    public IBrush Hover { get => GetValue(HoverProperty); set => SetValue(HoverProperty, value); }
    public LiquidGlass Surface => Glass;

    public PillWindow() => InitializeComponent();

    public PillWindow(Host host, IPlatform platform) : this()
    {
        (_host, _platform) = (host, platform);
        DataContext = host;
        _still = !platform.AnimationsEnabled;
        _frames.Tick += (_, _) => Step();
        host.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(Host.State)) _frames.Start(); };
        host.LookChanged += ApplyLook;
        Opened += (_, _) =>
        {
            platform.PrepareOverlay(this);
            ApplyLook();
            Place();
        };
        SizeChanged += (_, _) => KeepOnScreen();
        PositionChanged += (_, _) => WatchBehind();
        Closed += (_, _) => { _frames.Stop(); _behind?.Dispose(); };
        PointerPressed += StartDrag;
        PointerMoved += Drag;
        PointerReleased += EndDrag;
    }

    void ApplyLook()
    {
        if (_host is null) return;
        var size = _host.Settings.PillSize / 100.0;
        Glass.Tint = _host.Settings.Tint;
        if (size > 0) Scale.LayoutTransform = new ScaleTransform(size, size);
        if (_platform!.SeeBehind(this, _host.Settings is { LiveGlass: true, PillSize: > 0 }))
        {
            _behind ??= new ScreenBehind(_platform, (image, light) => Dispatcher.UIThread.Post(() => ShowBehind(image, light)));
            WatchBehind();
        }
        else
        {
            _behind?.Dispose();
            _behind = null;
            Glass.SetBehind(null);
            SetOverDark(ActualThemeVariant == Avalonia.Styling.ThemeVariant.Dark);
        }
        _frames.Start();
    }

    /// <summary>Where the pill sits the first time: bottom centre, just above the taskbar.</summary>
    void Place()
    {
        var area = (Screens.Primary ?? Screens.All[0]).WorkingArea;
        var size = PixelSize.FromSize(ClientSize, RenderScaling);
        Position = _host!.Settings is { PillX: { } x, PillY: { } y }
            ? new PixelPoint((int)x, (int)y)
            : new PixelPoint(area.X + (area.Width - size.Width) / 2, area.Bottom - size.Height);
        KeepOnScreen();
    }

    /// <summary>A monitor may have been unplugged, or a message may have made the pill wider.</summary>
    void KeepOnScreen()
    {
        if (_dragging || Screens.All.Count == 0) return;
        var size = PixelSize.FromSize(ClientSize, RenderScaling);
        var centre = new PixelPoint(Position.X + size.Width / 2, Position.Y + size.Height / 2);
        var area = (Screens.ScreenFromPoint(centre) ?? Screens.Primary ?? Screens.All[0]).WorkingArea;
        var edge = (int)(LiquidGlass.Shadow * RenderScaling);
        Position = new PixelPoint(
            Math.Clamp(Position.X, area.X - edge, Math.Max(area.X - edge, area.Right - size.Width + edge)),
            Math.Clamp(Position.Y, area.Y - edge, Math.Max(area.Y - edge, area.Bottom - size.Height + edge)));
        WatchBehind();
    }

    void WatchBehind() => _behind?.Watch(new PixelRect(Position, PixelSize.FromSize(ClientSize, RenderScaling)));

    public void ShowBehind(SkiaSharp.SKImage image, double light)
    {
        Glass.SetBehind(image);
        // Two thresholds, so mid-grey content does not make the text flicker between colours.
        SetOverDark(_overDark ? light < .56 : light < .44);
        Glass.InvalidateVisual();
    }

    void SetOverDark(bool dark)
    {
        _overDark = dark;
        _frames.Start();
        UpdateInk();
    }

    void UpdateInk()
    {
        var light = _overDark || Glass.Level > .55;
        Ink = light ? LightInk : DarkInk;
        Hover = light ? LightHover : DarkHover;
    }

    /// <summary>Advances the liquid by one frame, and stops itself once nothing is moving.</summary>
    public void Step()
    {
        if (_host is null) return;
        var wet = _host.State is PillState.Listening or PillState.Finishing;
        var target = wet ? FullLevel : 0;
        // Fills over about 400 ms and drains faster.
        Glass.Level = _still ? target : Approach(Glass.Level, target, wet ? .13 : .22);
        Glass.Voice = _still ? 0 : Approach(Glass.Voice, _host.State == PillState.Listening ? _host.Voice : 0, _frames.Interval == Calm ? .39 : .22);
        Glass.Darkness = _still ? (_overDark ? 1 : 0) : Approach(Glass.Darkness, _overDark ? 1 : 0, .16);
        UpdateInk();
        Glass.InvalidateVisual();
        // Filling and draining deserve smooth motion. Gentle ripples look the same at half the work.
        var pace = Glass.Level == target ? Calm : Smooth;
        if (_frames.Interval != pace) _frames.Interval = pace;
        if (_behind is not null) _behind.Dictating = wet;
        if ((!wet || _still) && Glass.Level == target && Glass.Darkness is 0 or 1 && Glass.Voice == 0) _frames.Stop();
    }

    static double Approach(double from, double to, double rate) => Math.Abs(to - from) < .004 ? to : from + (to - from) * rate;

    void StartDrag(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _dragging = true;
        _grabbedAt = this.PointToScreen(e.GetPosition(this));
        _origin = Position;
        e.Pointer.Capture(this);
    }

    void Drag(object? sender, PointerEventArgs e)
    {
        if (!_dragging) return;
        var now = this.PointToScreen(e.GetPosition(this));
        Position = new PixelPoint(_origin.X + now.X - _grabbedAt.X, _origin.Y + now.Y - _grabbedAt.Y);
    }

    void EndDrag(object? sender, PointerReleasedEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        e.Pointer.Capture(null);
        KeepOnScreen();
        _host?.RememberPosition(Position.X, Position.Y);
    }
}
