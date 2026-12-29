using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using BiliLite.Models.Common;
using Windows.Devices.Input;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Core;
using Windows.UI.Input;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using RefreshContainer = Microsoft.UI.Xaml.Controls.RefreshContainer;

namespace BiliLite.Controls
{
    // Only promote a mouse press after a drag is recognized. Ordinary clicks and real
    // touch (including the injected contact) must never start a second gesture.
    internal sealed class MouseTouch
    {
        private static readonly ConditionalWeakTable<FrameworkElement, MouseTouch> s_hosts = new();
        private static readonly ConditionalWeakTable<FrameworkElement, Action> s_actions = new();
        public static void Attach(FrameworkElement root) => s_hosts.GetValue(root, host => new MouseTouch(host));
        public static void RegisterHold(FrameworkElement target, Action action) => s_actions.Add(target, action);

        private readonly FrameworkElement m_root;
        private readonly Stopwatch m_duration = new Stopwatch();
        private Point m_screenStart, m_lastPosition;
        private Pointer m_pointer;
        private UIElement m_captureOwner;
        private bool m_captured;
        private bool m_sampleQueued;
        private MouseTouchGesture m_gesture;
        private FrameworkElement m_context;
        private Point m_contextPosition;
        private ScrollViewer m_vertical, m_horizontal;
        private readonly MouseTouchContact m_contact = new MouseTouchContact();

        private MouseTouch(FrameworkElement root)
        {
            m_root = root;
            root.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(Pressed), true);
            root.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler(Moved), true);
            root.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(Released), true);
            root.AddHandler(UIElement.PointerCanceledEvent, new PointerEventHandler(Canceled), true);
            root.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler(CaptureLost), true);
            root.Unloaded += (_, _) => { Reset(); m_contact.Close(); };
        }

        private void Pressed(object sender, PointerRoutedEventArgs e)
        {
            if (e.Pointer.PointerDeviceType == PointerDeviceType.Touch && e.Pointer.IsInContact &&
                m_contact.IsFirstContact(e.GetCurrentPoint(null).Position))
            {
                // An item may still be handling the original mouse press. Give its
                // ScrollViewer the new touch contact, including on nested replies.
                UIElement.TryStartDirectManipulation(e.Pointer);
            }
            if (e.Pointer.PointerDeviceType != PointerDeviceType.Mouse) return;
            Reset();
            var point = e.GetCurrentPoint(m_root);
            if (point.Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed ||
                point.Properties.IsRightButtonPressed || point.Properties.IsMiddleButtonPressed) return;

            m_pointer = e.Pointer;
            m_lastPosition = m_screenStart = Window.Current.CoreWindow.PointerPosition;
            if (!FindTargets(e.OriginalSource as UIElement))
            {
                Reset();
                return;
            }
            m_gesture = new MouseTouchGesture(m_horizontal != null, m_vertical != null);
            Window.Current.Activated += WindowActivated;
            if (m_vertical != null) m_vertical.Unloaded += Unloaded;
            if (m_horizontal != null) m_horizontal.Unloaded += Unloaded;
            if (m_context != null)
            {
                m_contextPosition = e.GetCurrentPoint(m_context).Position;
                m_context.Unloaded += Unloaded;
            }
            m_duration.Restart();
            CompositionTarget.Rendering += QueuePointerSample;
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
                // A regular button (e.g. an image inside a comment) can still be panned.
                // Toolbars and buttons that act on press own their mouse interaction.
                if (node is AppBarButton || node is ButtonBase { ClickMode: ClickMode.Press }) return false;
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
                if (node is RefreshContainer)
                {
                    // Even a list shorter than its viewport can be pulled to refresh.
                    m_vertical ??= viewport;
                    break;
                }
                if (node is Page) break;
            }
            if (!allowDrag) m_horizontal = m_vertical = null;
            return m_vertical != null || m_horizontal != null || m_context != null;
        }

        private void QueuePointerSample(object sender, object args)
        {
            // Releasing a button's capture raises routed events. Windows 10 XAML
            // can fail fast if those events reenter the protected render pass.
            if (m_sampleQueued || m_pointer == null) return;
            m_sampleQueued = true;
            _ = m_root.Dispatcher.RunAsync(CoreDispatcherPriority.Normal, TrackPointer);
        }

        private void TrackPointer()
        {
            m_sampleQueued = false;
            if (m_pointer == null) return;
            var window = Window.Current.CoreWindow;
            if ((window.GetKeyState(VirtualKey.LeftButton) & CoreVirtualKeyStates.Down) == 0 ||
                (window.GetKeyState(VirtualKey.RightButton) & CoreVirtualKeyStates.Down) != 0 ||
                (window.GetKeyState(VirtualKey.MiddleButton) & CoreVirtualKeyStates.Down) != 0)
            {
                Reset();
                return;
            }
            // A single sample per frame avoids replaying stale mouse positions when
            // pointer events arrive faster than the compositor can draw.
            UpdateDrag(window.PointerPosition);
            var context = m_context;
            if (context == null || !m_gesture.TryHold(m_duration.ElapsedMilliseconds) || !TakeCapture()) return;
            // Commit the hold before opening the flyout. Showing it can transfer capture
            // synchronously, and button-up must not open the menu or click the card again.
            CompositionTarget.Rendering -= QueuePointerSample;
            if (s_actions.TryGetValue(context, out var action)) action();
            else if (context.IsLoaded && context.ContextFlyout is FlyoutBase flyout)
                flyout.ShowAt(context, new FlyoutShowOptions { Position = m_contextPosition });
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
            if (e.Pointer.PointerDeviceType != PointerDeviceType.Mouse || m_pointer?.PointerId != e.Pointer.PointerId) return;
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
            if (!m_contact.Move(current)) Reset();
        }

        private void Released(object sender, PointerRoutedEventArgs e)
        {
            if (e.Pointer.PointerDeviceType != PointerDeviceType.Mouse || m_pointer?.PointerId != e.Pointer.PointerId) return;
            var point = e.GetCurrentPoint(m_root);
            if (!m_captured || point.Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonReleased)
            {
                Reset();
                return;
            }
            e.Handled = true;
            var releasedInside = !m_contact.Active || m_contact.Move(Window.Current.CoreWindow.PointerPosition);
            Reset(canceled: !releasedInside);
        }

        private void CaptureLost(object sender, PointerRoutedEventArgs e)
        {
            if (e.OriginalSource == m_root || e.OriginalSource == m_captureOwner) Canceled(sender, e);
        }

        private void Canceled(object sender, PointerRoutedEventArgs e)
        {
            if (e.Pointer.PointerDeviceType == PointerDeviceType.Mouse && e.Pointer.PointerId == m_pointer?.PointerId) Reset();
        }

        private void WindowActivated(object sender, WindowActivatedEventArgs e)
        {
            if (e.WindowActivationState == CoreWindowActivationState.Deactivated) Reset();
        }

        private void Unloaded(object sender, RoutedEventArgs e) => Reset();

        private void Reset(bool canceled = true)
        {
            if (m_pointer == null) return;
            var pointer = m_pointer;
            m_pointer = null;
            Window.Current.Activated -= WindowActivated;
            if (m_vertical != null) m_vertical.Unloaded -= Unloaded;
            if (m_horizontal != null) m_horizontal.Unloaded -= Unloaded;
            if (m_context != null) m_context.Unloaded -= Unloaded;
            m_contact.End(canceled);
            m_vertical = m_horizontal = null;
            m_context = null;
            m_captureOwner = null;
            m_gesture = null;
            CompositionTarget.Rendering -= QueuePointerSample;
            m_duration.Stop();
            if (m_captured) m_root.ReleasePointerCapture(pointer);
            m_captured = false;
        }
    }
}
