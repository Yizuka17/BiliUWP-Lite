using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using BiliLite.Models.Common;
using Windows.Devices.Input;
using Windows.Foundation;
using Windows.System;
using Windows.UI;
using Windows.UI.Core;
using Windows.UI.Input;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using RefreshContainer = Microsoft.UI.Xaml.Controls.RefreshContainer;
using RefreshVisualizerState = Microsoft.UI.Xaml.Controls.RefreshVisualizerState;

namespace BiliLite.Controls
{
    // One recognizer per window/dialog. Never inject input into the system or duplicate real touch.
    internal sealed class MouseTouch
    {
        private static readonly ConditionalWeakTable<FrameworkElement, MouseTouch> s_hosts = new();
        private static readonly ConditionalWeakTable<FrameworkElement, Action> s_actions = new();
        public static void Attach(FrameworkElement root) => s_hosts.GetValue(root, host => new MouseTouch(host));
        public static void RegisterHold(FrameworkElement target, Action action) => s_actions.Add(target, action);

        private readonly FrameworkElement m_root;
        private readonly DispatcherTimer m_timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        private readonly Stopwatch m_duration = new Stopwatch();
        private Point m_screenStart, m_lastPosition;
        private Pointer m_pointer;
        private UIElement m_captureOwner;
        private bool m_captured;
        private Point m_start;
        private MouseTouchGesture m_gesture;
        private FrameworkElement m_context;
        private ScrollViewer m_vertical, m_horizontal;
        private RefreshContainer m_refresh;
        private Popup m_hint;

        private MouseTouch(FrameworkElement root)
        {
            m_root = root;
            root.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(Pressed), true);
            root.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler(Moved), true);
            root.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(Released), true);
            root.AddHandler(UIElement.PointerCanceledEvent, new PointerEventHandler(Canceled), true);
            root.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler(CaptureLost), true);
            root.Unloaded += Unloaded;
            m_timer.Tick += TrackPointer;
        }

        private void Pressed(object sender, PointerRoutedEventArgs e)
        {
            if (e.Pointer.PointerDeviceType != PointerDeviceType.Mouse) return;
            Reset();
            var point = e.GetCurrentPoint(m_root);
            if (point.Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed ||
                point.Properties.IsRightButtonPressed || point.Properties.IsMiddleButtonPressed) return;

            m_pointer = e.Pointer;
            m_start = point.Position;
            m_lastPosition = m_screenStart = Window.Current.CoreWindow.PointerPosition;
            if (!FindTargets(e.OriginalSource as UIElement))
            {
                Reset();
                return;
            }
            m_gesture = new MouseTouchGesture(m_horizontal?.HorizontalOffset, m_vertical?.VerticalOffset);
            Window.Current.Activated += WindowActivated;
            if (m_vertical != null) m_vertical.Unloaded += Unloaded;
            if (m_horizontal != null) m_horizontal.Unloaded += Unloaded;
            if (m_context != null) m_context.Unloaded += Unloaded;
            m_duration.Restart();
            m_timer.Start();
        }

        private bool FindTargets(UIElement source)
        {
            ScrollViewer viewport = null;
            bool allowDrag = true;
            for (var node = source; node != null && node != m_root; node = VisualTreeHelper.GetParent(node) as UIElement)
            {
                // These controls already own mouse gestures, selection or drag-and-drop.
                if (node is PlayerControl || node is RangeBase || node is Thumb || node is ComboBox ||
                    node is TextBox || node is RichEditBox || node is PasswordBox || node is ToggleSwitch ||
                    node is Microsoft.Toolkit.Uwp.UI.Controls.GridSplitter || node is ContentDialog) return false;
                if (node is TextBlock { IsTextSelectionEnabled: true } ||
                    node is RichTextBlock { IsTextSelectionEnabled: true } ||
                    node is ListViewBase { CanDragItems: true } || node.CanDrag) allowDrag = false;

                if (node.PointerCaptures?.Any(p => p.PointerId == m_pointer.PointerId) == true)
                    m_captureOwner = node;
                if (m_context == null && node is FrameworkElement element &&
                    (s_actions.TryGetValue(element, out _) ||
                     element.ReadLocalValue(UIElement.ContextFlyoutProperty) is FlyoutBase)) m_context = element;
                if (node is Button && m_context == null) return false;
                if (node is ScrollViewer scroll)
                {
                    if (scroll.ZoomMode == ZoomMode.Enabled) return false;
                    if (scroll.VerticalScrollMode != ScrollMode.Disabled)
                    {
                        viewport = scroll;
                        if (scroll.ScrollableHeight > 0) m_vertical ??= scroll;
                    }
                    if (scroll.HorizontalScrollMode != ScrollMode.Disabled && scroll.ScrollableWidth > 0)
                        m_horizontal ??= scroll;
                }
                if (node is RefreshContainer refresh)
                {
                    m_vertical ??= viewport;
                    if (m_vertical == viewport) m_refresh = refresh;
                    break;
                }
                if (node is Page) break;
            }
            if (!allowDrag) m_horizontal = m_vertical = null;
            return m_vertical != null || m_horizontal != null || m_context != null;
        }

        private void TrackPointer(object sender, object args)
        {
            if (m_pointer == null) return;
            var window = Window.Current.CoreWindow;
            if ((window.GetKeyState(VirtualKey.LeftButton) & CoreVirtualKeyStates.Down) == 0 ||
                (window.GetKeyState(VirtualKey.RightButton) & CoreVirtualKeyStates.Down) != 0 ||
                (window.GetKeyState(VirtualKey.MiddleButton) & CoreVirtualKeyStates.Down) != 0)
            {
                Reset();
                return;
            }
            // Windows can coalesce or consume PointerMoved over list items. Sample only
            // while the left button is held and share the same coordinates with Moved.
            UpdateDrag(window.PointerPosition);
            if (m_gesture?.Mode != MouseTouchMode.Pending || m_context == null || m_duration.ElapsedMilliseconds < 600) return;
            if (!TakeCapture()) return;
            m_gesture.Hold();
            // Dedicated hold actions start immediately. A context menu waits for release
            // so that holding a card and then pulling still scrolls or refreshes.
            if (s_actions.TryGetValue(m_context, out var action)) action();
        }

        private bool TakeCapture()
        {
            if (m_captured) return true;
            var owner = m_captureOwner;
            m_captureOwner = null;
            owner?.ReleasePointerCapture(m_pointer);
            m_captured = m_pointer != null && m_root.CapturePointer(m_pointer);
            if (!m_captured) Reset();
            return m_captured;
        }

        private void Moved(object sender, PointerRoutedEventArgs e)
        {
            if (m_pointer?.PointerId != e.Pointer.PointerId) return;
            var point = e.GetCurrentPoint(m_root);
            if (!point.Properties.IsLeftButtonPressed || point.Properties.IsRightButtonPressed ||
                point.Properties.IsMiddleButtonPressed) { Reset(); return; }
            UpdateDrag(Window.Current.CoreWindow.PointerPosition);
            if (m_captured) e.Handled = true;
        }

        private void UpdateDrag(Point current)
        {
            if (current == m_lastPosition) return;
            m_lastPosition = current;
            m_gesture.Move(current.X - m_screenStart.X, current.Y - m_screenStart.Y);
            if (m_gesture.Mode == MouseTouchMode.Pending || m_gesture.Mode == MouseTouchMode.Holding) return;
            if (m_gesture.Mode == MouseTouchMode.Canceled) { Reset(); return; }
            if (!TakeCapture()) return;
            if (m_context != null)
            {
                m_context.Unloaded -= Unloaded;
                m_context = null;
            }
            if (m_gesture.Mode == MouseTouchMode.Horizontal)
            {
                m_horizontal.ChangeView(Math.Min(m_horizontal.ScrollableWidth, m_gesture.Offset), null, null, true);
                return;
            }

            var offset = Math.Min(m_vertical.ScrollableHeight, m_gesture.Offset);
            if (Math.Abs(offset - m_vertical.VerticalOffset) > 0.5)
                m_vertical.ChangeView(null, offset, null, true);
            if (m_gesture != null) UpdateHint();
        }

        private bool CanRefresh => m_refresh != null && m_refresh.IsLoaded && !PullToRefresh.GetIsBusy(m_refresh)
            && m_refresh.Visualizer?.State != RefreshVisualizerState.Refreshing;

        private void UpdateHint()
        {
            if (m_gesture.Pull <= 0 || !CanRefresh)
            {
                if (m_hint != null) m_hint.IsOpen = false;
                return;
            }
            if (m_hint == null)
            {
                var dark = m_refresh.ActualTheme == ElementTheme.Dark;
                m_hint = new Popup
                {
                    IsHitTestVisible = false,
                    Child = new Border
                    {
                        Background = new SolidColorBrush(dark ? Colors.DimGray : Colors.WhiteSmoke),
                        Width = 104, Padding = new Thickness(0, 7, 0, 7), CornerRadius = new CornerRadius(18),
                        Child = new TextBlock
                        {
                            Foreground = new SolidColorBrush(dark ? Colors.White : Colors.Black),
                            TextAlignment = TextAlignment.Center
                        }
                    }
                };
            }
            var origin = m_refresh.TransformToVisual(null).TransformPoint(new Point());
            ((TextBlock)((Border)m_hint.Child).Child).Text = m_gesture.Ready ? "松开刷新" : "下拉刷新";
            m_hint.HorizontalOffset = origin.X + (m_refresh.ActualWidth - 104) / 2;
            m_hint.VerticalOffset = origin.Y + Math.Min(1, m_gesture.Pull / MouseTouchGesture.RefreshThreshold) * 40;
            m_hint.IsOpen = true;
        }

        private void Released(object sender, PointerRoutedEventArgs e)
        {
            if (m_pointer?.PointerId != e.Pointer.PointerId) return;
            var point = e.GetCurrentPoint(m_root);
            if (!m_captured || point.Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonReleased)
            {
                Reset();
                return;
            }
            e.Handled = true;
            m_gesture.Move(point.Position.X - m_start.X, point.Position.Y - m_start.Y);
            var refresh = m_gesture.Ready && CanRefresh && m_vertical.VerticalOffset <= 0.5 ? m_refresh : null;
            var context = m_gesture.Mode == MouseTouchMode.Holding ? m_context : null;
            Reset();
            if (refresh != null) refresh.RequestRefresh();
            else if (context?.ContextFlyout != null && context.IsLoaded)
                context.ContextFlyout.ShowAt(context, new FlyoutShowOptions { Position = e.GetCurrentPoint(context).Position });
        }

        private void CaptureLost(object sender, PointerRoutedEventArgs e)
        {
            if (e.OriginalSource == m_root || e.OriginalSource == m_captureOwner) Canceled(sender, e);
        }

        private void Canceled(object sender, PointerRoutedEventArgs e)
        {
            if (e.Pointer.PointerId == m_pointer?.PointerId) Reset();
        }

        private void WindowActivated(object sender, WindowActivatedEventArgs e)
        {
            if (e.WindowActivationState == CoreWindowActivationState.Deactivated) Reset();
        }

        private void Unloaded(object sender, RoutedEventArgs e) => Reset();

        private void Reset()
        {
            if (m_pointer == null) return;
            var pointer = m_pointer;
            m_pointer = null;
            Window.Current.Activated -= WindowActivated;
            if (m_vertical != null) m_vertical.Unloaded -= Unloaded;
            if (m_horizontal != null) m_horizontal.Unloaded -= Unloaded;
            if (m_context != null) m_context.Unloaded -= Unloaded;
            if (m_hint != null) m_hint.IsOpen = false;
            m_hint = null;
            m_vertical = m_horizontal = null;
            m_context = null;
            m_captureOwner = null;
            m_refresh = null;
            m_gesture = null;
            m_timer.Stop();
            m_duration.Stop();
            if (m_captured) m_root.ReleasePointerCapture(pointer);
            m_captured = false;
        }
    }
}
