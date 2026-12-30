using System;
using System.Collections.Generic;
using Windows.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using BiliLite.Extensions;
using BiliLite.Modules;
using BiliLite.Player;

//https://go.microsoft.com/fwlink/?LinkId=234236 上介绍了“用户控件”项模板

namespace BiliLite.Controls;

public sealed partial class PlayerProgressBar : UserControl
{
    public static readonly DependencyProperty PositionProperty =
        DependencyProperty.Register("Position", typeof(double), typeof(PlayerProgressBar), new PropertyMetadata(0.0, OnPositionChanged));

    public static readonly DependencyProperty DurationProperty =
        DependencyProperty.Register("Duration", typeof(double), typeof(PlayerProgressBar), new PropertyMetadata(0.0, OnDurationChanged));

    public static readonly DependencyProperty PlayedColorProperty =
        DependencyProperty.Register("PlayedColor", typeof(Brush), typeof(PlayerProgressBar), new PropertyMetadata(new SolidColorBrush(Colors.Blue)));

    public static readonly DependencyProperty ThumbIconProperty =
        DependencyProperty.Register("ThumbIcon", typeof(ImageSource), typeof(PlayerProgressBar), new PropertyMetadata(null));

    private uint? _trackPointer;
    public bool IsDragging => _trackPointer.HasValue;

    public double Position
    {
        get => (double)GetValue(PositionProperty);
        set => SetValue(PositionProperty, value);
    }

    public double Duration
    {
        get => (double)GetValue(DurationProperty);
        set => SetValue(DurationProperty, value);
    }

    public Brush PlayedColor
    {
        get => (Brush)GetValue(PlayedColorProperty);
        set => SetValue(PlayedColorProperty, value);
    }

    public ImageSource ThumbIcon
    {
        get => (ImageSource)GetValue(ThumbIconProperty);
        set => SetValue(ThumbIconProperty, value);
    }

    public bool IsCompact
    {
        get => ProgressThumb.Visibility == Visibility.Collapsed;
        set
        {
            ProgressThumb.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
            TrackGrid.Height = value ? 5 : 24;
            ChapterStrip.Height = value ? 16 : 21;
            ChapterMarkers.Height = value ? 5 : 15;
        }
    }
    public event EventHandler<double> PositionChanged;

    public PlayerProgressBar()
    {
        this.InitializeComponent();
        TrackGrid.SizeChanged += (_, _) => { UpdateProgress(); RenderSegments(); };
        Unloaded += (_, _) => CancelDrag();
    }

    private IReadOnlyList<PlayerInfoViewPoint> _chapters = Array.Empty<PlayerInfoViewPoint>();
    private bool _showChapters = true;
    public bool ShowChapters
    {
        get => _showChapters;
        set { _showChapters = value; RenderChapters(); }
    }

    public void SetChapters(IReadOnlyList<PlayerInfoViewPoint> chapters)
    {
        CancelDrag();
        _chapters = chapters;
        RenderChapters();
    }

    private void RenderChapters()
    {
        ChapterStrip.Children.Clear();
        ChapterStrip.ColumnDefinitions.Clear();
        ChapterMarkers.Children.Clear();
        ChapterMarkers.ColumnDefinitions.Clear();
        ChapterStrip.Visibility = Visibility.Collapsed;
        if (!ShowChapters || _chapters.Count == 0 || !PlayerSeek.IsFinite(Duration) || Duration <= 0) return;

        // 两层使用相同的星号列宽，窗口大小改变时标题和轨道分隔线保持对齐。
        void AddColumn(double seconds)
        {
            var width = new GridLength(seconds, GridUnitType.Star);
            ChapterStrip.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
            ChapterMarkers.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        }

        double previousEnd = 0;
        for (int i = 0; i < _chapters.Count; i++)
        {
            var chapter = _chapters[i];
            if (chapter.From >= Duration) break;
            var end = PlayerInfoViewPoint.EndAt(_chapters, i, Duration);
            if (end <= previousEnd) continue;
            int column = ChapterStrip.ColumnDefinitions.Count;
            AddColumn(end - previousEnd);
            previousEnd = end;
            var title = string.IsNullOrWhiteSpace(chapter.Content) ? chapter.From.ProgressToTime() : chapter.Content.Trim();
            var button = new Button
            {
                Style = (Style)ChapterStrip.Resources["ChapterButtonStyle"],
                Margin = new Thickness(0, 0, end < Duration ? 2 : 0, 0),
                Tag = chapter,
                Content = new Viewbox
                {
                    StretchDirection = StretchDirection.DownOnly,
                    Child = new TextBlock { Text = title, FontSize = IsCompact ? 10 : 12, TextWrapping = TextWrapping.NoWrap }
                }
            };
            ToolTipService.SetToolTip(button, $"{chapter.From.ProgressToTime()}  {title}");
            Windows.UI.Xaml.Automation.AutomationProperties.SetName(button, title);
            button.Click += Chapter_Click;
            Grid.SetColumn(button, column);
            ChapterStrip.Children.Add(button);
            if (end >= Duration) break;
            var divider = new Rectangle
            {
                Width = 2, HorizontalAlignment = HorizontalAlignment.Right,
                Fill = new SolidColorBrush(Color.FromArgb(200, 0, 0, 0))
            };
            Grid.SetColumn(divider, column);
            ChapterMarkers.Children.Add(divider);
        }
        if (previousEnd == 0) return;
        if (previousEnd < Duration) AddColumn(Duration - previousEnd);
        ChapterStrip.Visibility = Visibility.Visible;
    }

    private void Chapter_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: PlayerInfoViewPoint chapter } && chapter.From < Duration)
            PositionChanged?.Invoke(this, chapter.From);
    }

    public sealed class TimelineSegment
    {
        public double Start { get; set; }
        public double End { get; set; }
        public Color Color { get; set; }
    }
    private IReadOnlyList<TimelineSegment> m_segments = Array.Empty<TimelineSegment>();
    public void SetSegments(IReadOnlyList<TimelineSegment> segments)
    {
        m_segments = segments ?? Array.Empty<TimelineSegment>();
        RenderSegments();
    }
    private static void OnDurationChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var control = (PlayerProgressBar)d;
        control.UpdateProgress();
        control.RenderSegments();
        control.RenderChapters();
    }
    private void RenderSegments()
    {
        if (SegmentCanvas == null) return;
        SegmentCanvas.Children.Clear();
        if (Duration <= 0 || double.IsNaN(Duration) || double.IsInfinity(Duration) || TrackGrid.ActualWidth <= 0) return;
        foreach (var segment in m_segments)
        {
            var start = Math.Max(0, Math.Min(Duration, segment.Start));
            var end = Math.Max(start, Math.Min(Duration, segment.End));
            var left = start / Duration * TrackGrid.ActualWidth;
            var width = Math.Min(TrackGrid.ActualWidth - left, Math.Max(3, (end - start) / Duration * TrackGrid.ActualWidth));
            var rectangle = new Rectangle { Width = width, Height = 5, Fill = new SolidColorBrush(segment.Color) };
            Canvas.SetLeft(rectangle, left);
            SegmentCanvas.Children.Add(rectangle);
        }
    }

    private static void OnPositionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var control = (PlayerProgressBar)d;
        if (!control.IsDragging) control.UpdateProgress();
    }

    private void UpdateProgress() => DisplayPosition(Position);

    private void DisplayPosition(double position)
    {
        var x = PlayerSeek.ClampRatio(position, Duration) * TrackGrid.ActualWidth;
        ProgressRectangle.Width = x;
        Canvas.SetLeft(ProgressThumb, x - ProgressThumb.Width / 2);
    }

    private bool TryGetPosition(double x, out double position) =>
        PlayerSeek.TryGetTrackPosition(x, TrackGrid.ActualWidth, Duration, out position);

    private void ShowPreview(double position)
    {
        if (IsCompact) return;
        string title = null;
        if (ShowChapters)
        {
            for (var i = 0; i < _chapters.Count; i++)
            {
                if (position >= PlayerInfoViewPoint.EndAt(_chapters, i, Duration)) continue;
                title = _chapters[i].Content;
                break;
            }
        }
        var time = ((long)position).ProgressToTime();
        PreviewText.Text = string.IsNullOrWhiteSpace(title) ? time : $"{time}  {title}";
        var width = TrackGrid.ActualWidth;
        Preview.MaxWidth = width;
        Preview.Visibility = Visibility.Visible;
        Preview.Measure(new Size(width, double.PositiveInfinity));
        var x = PlayerSeek.ClampRatio(position, Duration) * width;
        var previewWidth = Math.Min(width, Preview.DesiredSize.Width);
        Canvas.SetLeft(Preview, Math.Clamp(x - previewWidth / 2, 0, width - previewWidth));
    }

    // 圆点和轨道共用原生指针捕获。抬起时读取最终坐标，避免拖拽增量丢掉最后一帧。
    private void TrackGrid_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(TrackGrid);
        if (!point.Properties.IsPrimary || IsDragging ||
            (e.Pointer.PointerDeviceType == Windows.Devices.Input.PointerDeviceType.Mouse && !point.Properties.IsLeftButtonPressed) ||
            !TryGetPosition(point.Position.X, out var position)) return;
        if (!TrackGrid.CapturePointer(e.Pointer)) return;
        e.Handled = true;
        _trackPointer = e.Pointer.PointerId;
        VisualStateManager.GoToState(ProgressThumb, "Pressed", true);
        DisplayPosition(position);
        ShowPreview(position);
    }

    private void TrackGrid_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (IsDragging && _trackPointer != e.Pointer.PointerId) return;
        var point = e.GetCurrentPoint(TrackGrid);
        if (!TryGetPosition(point.Position.X, out var position)) return;
        if (_trackPointer.HasValue)
        {
            e.Handled = true;
            DisplayPosition(position);
        }
        ShowPreview(position);
    }

    private void TrackGrid_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_trackPointer != e.Pointer.PointerId) return;
        e.Handled = true;
        var x = e.GetCurrentPoint(TrackGrid).Position.X;
        _trackPointer = null;
        TrackGrid.ReleasePointerCapture(e.Pointer);
        VisualStateManager.GoToState(ProgressThumb, "Normal", true);
        Preview.Visibility = Visibility.Collapsed;
        if (TryGetPosition(x, out var position)) PositionChanged?.Invoke(this, position);
        else UpdateProgress();
    }

    private void CancelDrag()
    {
        Preview.Visibility = Visibility.Collapsed;
        if (!IsDragging) return;
        _trackPointer = null;
        TrackGrid.ReleasePointerCaptures();
        VisualStateManager.GoToState(ProgressThumb, "Normal", true);
        UpdateProgress();
    }

    private void TrackGrid_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        if (_trackPointer == e.Pointer.PointerId) CancelDrag();
    }

    private void TrackGrid_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (!IsDragging) Preview.Visibility = Visibility.Collapsed;
    }

    private void Timeline_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e) => e.Handled = true;
}
