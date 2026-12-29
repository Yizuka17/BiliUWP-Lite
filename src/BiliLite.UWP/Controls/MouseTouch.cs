using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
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

namespace BiliLite.Controls
{
    // Feed the same contact to Windows from press to release. XAML decides which
    // control receives it and whether it pans, pages, holds or pulls to refresh.
    internal sealed class MouseTouch
    {
        private static readonly ConditionalWeakTable<FrameworkElement, MouseTouch> s_hosts = new();
        private static readonly ConditionalWeakTable<FrameworkElement, Action> s_actions = new();
        public static void Attach(FrameworkElement root) => s_hosts.GetValue(root, host => new MouseTouch(host));
        public static void RegisterHold(FrameworkElement target, Action action) => s_actions.Add(target, action);

        private readonly FrameworkElement m_root;
        private readonly MouseTouchContact m_contact = new MouseTouchContact();
        private readonly Stopwatch m_lastMove = new Stopwatch();
        private readonly Stopwatch m_pressDuration = new Stopwatch();
        private Pointer m_pointer;
        private Page m_page;
        private UIElement m_owner;
        private FrameworkElement m_context;
        private Point m_contextPosition;
        private bool m_sampleQueued, m_captured, m_awaitingDown;
        private Point m_start;

        private MouseTouch(FrameworkElement root)
        {
            m_root = root;
            root.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(Pressed), true);
            root.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler(Moved), true);
            root.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(Released), true);
            root.AddHandler(UIElement.PointerCanceledEvent, new PointerEventHandler(Canceled), true);
            root.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler(CaptureLost), true);
            root.Unloaded += (_, _) => { Reset(); m_contact.Close(); };
            root.AddHandler(UIElement.HoldingEvent, new HoldingEventHandler(Holding), true);
        }

        private void Pressed(object sender, PointerRoutedEventArgs e)
        {
            if (e.Pointer.PointerDeviceType == PointerDeviceType.Touch && m_awaitingDown)
            {
                var client = e.GetCurrentPoint(null).Position;
                if (Math.Abs(client.X - m_start.X) <= 1 && Math.Abs(client.Y - m_start.Y) <= 1)
                {
                    m_awaitingDown = false;
                    // List items can still own the physical mouse press. Let XAML
                    // start the touch manipulation independently of that press.
                    UIElement.TryStartDirectManipulation(e.Pointer);
                }
            }
            if (e.Pointer.PointerDeviceType != PointerDeviceType.Mouse) return;
            Reset();
            var point = e.GetCurrentPoint(m_root);
            if (point.Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed ||
                point.Properties.IsRightButtonPressed || point.Properties.IsMiddleButtonPressed) return;

            m_pointer = e.Pointer;
            var window = Window.Current.CoreWindow;
            var screen = window.PointerPosition;
            if (!CanMap(e.OriginalSource as UIElement) || !m_contact.Move(screen))
            {
                Reset();
                return;
            }
            m_start = new Point(screen.X - window.Bounds.Left, screen.Y - window.Bounds.Top);
            m_awaitingDown = true;
            if (m_page != null) m_page.Unloaded += Unloaded;
            if (m_context != null) m_contextPosition = e.GetCurrentPoint(m_context).Position;
            Window.Current.Activated += WindowActivated;
            m_lastMove.Restart();
            m_pressDuration.Restart();
            CompositionTarget.Rendering += QueuePointerSample;
        }

        private bool CanMap(UIElement source)
        {
            for (var node = source; node != null && node != m_root; node = VisualTreeHelper.GetParent(node) as UIElement)
            {
                // Keep editing, drag-and-drop and dedicated player gestures intact.
                if (node is PlayerControl || node is RangeBase || node is Thumb || node is ComboBox ||
                    node is TextBox || node is RichEditBox || node is PasswordBox || node is ToggleSwitch ||
                    node is Microsoft.Toolkit.Uwp.UI.Controls.GridSplitter || node is Microsoft.UI.Xaml.Controls.TabViewItem ||
                    node is TextBlock { IsTextSelectionEnabled: true } ||
                    node is RichTextBlock { IsTextSelectionEnabled: true } ||
                    node is ListViewBase { CanDragItems: true } || node.CanDrag ||
                    node is ButtonBase { ClickMode: ClickMode.Press }) return false;
                if (node.PointerCaptures?.Any(p => p.PointerId == m_pointer.PointerId) == true)
                {
                    if (node is Panel) return false;
                    m_owner = node;
                }
                if (m_context == null && node is FrameworkElement element &&
                    (s_actions.TryGetValue(element, out _) ||
                     element.ReadLocalValue(UIElement.ContextFlyoutProperty) is FlyoutBase)) m_context = element;
                if (node is Page page)
                {
                    m_page = page;
                    break;
                }
            }
            return source != null;
        }

        private bool TakeCapture()
        {
            if (m_pointer == null) return false;
            if (m_captured) return true;
            var owner = m_owner;
            m_owner = null;
            owner?.ReleasePointerCapture(m_pointer);
            m_captured = m_pointer != null && m_root.CapturePointer(m_pointer);
            return m_captured;
        }

        private void Holding(object sender, HoldingRoutedEventArgs e)
        {
            if (e.Handled || e.HoldingState != HoldingState.Started || m_context == null ||
                e.PointerDeviceType != PointerDeviceType.Touch || m_captured) return;
            e.Handled = true;
            ShowContext();
        }

        private void ShowContext()
        {
            var context = m_context;
            if (context == null || !context.IsLoaded || !TakeCapture()) return;
            var position = m_contextPosition;
            m_context = null;
            m_contact.End(true);
            CompositionTarget.Rendering -= QueuePointerSample;
            if (s_actions.TryGetValue(context, out var action)) action();
            else if (context.ContextFlyout is FlyoutBase flyout && !flyout.IsOpen)
                flyout.ShowAt(context, new FlyoutShowOptions { Position = position });
        }

        private void QueuePointerSample(object sender, object args)
        {
            if (m_sampleQueued || m_pointer == null) return;
            m_sampleQueued = true;
            _ = m_root.Dispatcher.RunAsync(CoreDispatcherPriority.Normal, TrackPointer);
        }

        private void TrackPointer()
        {
            m_sampleQueued = false;
            if (m_pointer == null || !m_contact.Active) return;
            var window = Window.Current.CoreWindow;
            if ((window.GetKeyState(VirtualKey.RightButton) & CoreVirtualKeyStates.Down) != 0 ||
                (window.GetKeyState(VirtualKey.MiddleButton) & CoreVirtualKeyStates.Down) != 0)
            {
                Reset();
                return;
            }
            Sample((window.GetKeyState(VirtualKey.LeftButton) & CoreVirtualKeyStates.Down) == 0);
        }

        private void Sample(bool released)
        {
            m_lastMove.Restart();
            if (!m_contact.Active) { Reset(); return; }
            var current = Window.Current.CoreWindow.PointerPosition;
            if (!m_contact.Move(current)) { Reset(); return; }
            // XAML routes the original mouse press before we can see it. Withdraw
            // only its click when it leaves the Windows drag rectangle. The touch
            // has already received DOWN and every move, including inside that area.
            if (!m_captured && m_contact.OutsideClickBounds)
            {
                m_context = null;
                if (!TakeCapture()) { Reset(); return; }
            }
            // An ordinary click still belongs to the original control. Cancel its
            // duplicate touch tap; after capture the touch alone owns the release.
            if (released) Reset(canceled: !m_captured);
            // A list item that already claimed the physical press can suppress
            // Holding on a second pointer. Keep its menu available before release.
            else if (m_context != null && !m_captured && m_pressDuration.ElapsedMilliseconds >= 600)
                ShowContext();
        }

        private void Moved(object sender, PointerRoutedEventArgs e)
        {
            if (e.Pointer.PointerDeviceType != PointerDeviceType.Mouse || m_pointer?.PointerId != e.Pointer.PointerId) return;
            if (m_captured) e.Handled = true;
            if (m_lastMove.ElapsedMilliseconds >= 16) Sample(false);
        }

        private void Released(object sender, PointerRoutedEventArgs e)
        {
            if (e.Pointer.PointerDeviceType != PointerDeviceType.Mouse || m_pointer?.PointerId != e.Pointer.PointerId) return;
            if (m_captured) e.Handled = true;
            if (e.GetCurrentPoint(m_root).Properties.PointerUpdateKind == PointerUpdateKind.LeftButtonReleased)
                Sample(true);
            else Reset();
        }

        private void CaptureLost(object sender, PointerRoutedEventArgs e)
        {
            if (e.OriginalSource == m_root || e.OriginalSource == m_owner) Canceled(sender, e);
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
            m_awaitingDown = false;
            Window.Current.Activated -= WindowActivated;
            CompositionTarget.Rendering -= QueuePointerSample;
            m_lastMove.Stop();
            if (m_page != null) m_page.Unloaded -= Unloaded;
            m_page = null;
            m_owner = m_context = null;
            m_pressDuration.Stop();
            m_contact.End(canceled);
            if (m_captured) m_root.ReleasePointerCapture(pointer);
            m_captured = false;
        }
    }
}
