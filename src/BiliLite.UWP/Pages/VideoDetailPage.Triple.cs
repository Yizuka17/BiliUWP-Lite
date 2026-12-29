using System;
using System.Diagnostics;
using BiliLite.Extensions.Notifications;
using BiliLite.Models.Common.Video;
using Windows.Devices.Input;
using Windows.Foundation;
using Windows.UI.Core;
using Windows.UI.Input;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Shapes;

namespace BiliLite.Pages
{
    public sealed partial class VideoDetailPage
    {
        private readonly DispatcherTimer m_tripleTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        private readonly Stopwatch m_tripleClock = new Stopwatch();
        private TriplePress m_triplePress;
        private Pointer m_triplePointer;
        private Point m_likeOrigin;
        private string m_tripleAid;

        private void InitializeTripleGesture()
        {
            LikeArea.AddHandler(PointerPressedEvent, new PointerEventHandler(LikePressed), true);
            LikeArea.PointerMoved += LikeMoved;
            LikeArea.PointerReleased += LikeReleased;
            LikeArea.PointerCanceled += LikeCanceled;
            LikeArea.PointerCaptureLost += LikeCanceled;
            LikeArea.Unloaded += (_, _) => StopTripleGesture();
            m_tripleTimer.Tick += TripleTick;
        }

        private void LikePressed(object sender, PointerRoutedEventArgs e)
        {
            var point = e.GetCurrentPoint(LikeArea);
            if (m_triplePointer != null || !point.Properties.IsPrimary ||
                (e.Pointer.PointerDeviceType != PointerDeviceType.Touch &&
                 point.Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed)) return;

            // Own the press from the start, so a canceled hold cannot also invoke the button's
            // normal Click command. Keyboard and accessibility invocations still use that command.
            StopTripleGesture();
            var button = NormalLike.Visibility == Visibility.Visible ? NormalLike : AccentLike;
            button.ReleasePointerCapture(e.Pointer);
            if (!LikeArea.CapturePointer(e.Pointer)) return;
            e.Handled = true;
            m_triplePointer = e.Pointer;
            var screen = Window.Current.CoreWindow.PointerPosition;
            m_likeOrigin = new Point(screen.X - point.Position.X, screen.Y - point.Position.Y);
            m_tripleAid = m_viewModel.VideoInfo?.Aid;
            m_triplePress = new TriplePress();
            m_tripleClock.Restart();
            Window.Current.Activated += TripleWindowActivated;
            m_tripleTimer.Start();
        }

        private bool InsideLikeArea(Point p)
        {
            return p.X >= 0 && p.X < LikeArea.ActualWidth && p.Y >= 0 && p.Y < LikeArea.ActualHeight;
        }

        private void LikeMoved(object sender, PointerRoutedEventArgs e)
        {
            if (e.Pointer.PointerId != m_triplePointer?.PointerId) return;
            if (!InsideLikeArea(e.GetCurrentPoint(LikeArea).Position) || !e.Pointer.IsInContact) EndTriplePress(false);
        }

        private void LikeReleased(object sender, PointerRoutedEventArgs e)
        {
            if (e.Pointer.PointerId != m_triplePointer?.PointerId) return;
            e.Handled = true;
            EndTriplePress(InsideLikeArea(e.GetCurrentPoint(LikeArea).Position));
        }

        private void LikeCanceled(object sender, PointerRoutedEventArgs e)
        {
            if (e.Pointer.PointerId == m_triplePointer?.PointerId) EndTriplePress(false);
        }

        private void TripleWindowActivated(object sender, WindowActivatedEventArgs e)
        {
            if (e.WindowActivationState == CoreWindowActivationState.Deactivated) EndTriplePress(false);
        }

        private void EndTriplePress(bool inside)
        {
            if (m_triplePointer == null) return;
            var tap = m_triplePress.Release(m_tripleClock.Elapsed.TotalMilliseconds, inside);
            var pointer = m_triplePointer;
            m_triplePointer = null;
            Window.Current.Activated -= TripleWindowActivated;
            LikeArea.ReleasePointerCapture(pointer);
            if (m_triplePress.Finished) HideTripleRings();
            if (tap && m_tripleAid != null && m_tripleAid == m_viewModel.VideoInfo?.Aid && !m_viewModel.TripleBusy)
                m_viewModel.LikeCommand.Execute(null);
        }

        private void StopTripleGesture()
        {
            EndTriplePress(false);
            HideTripleRings();
        }

        private void HideTripleRings()
        {
            m_tripleTimer.Stop();
            m_tripleClock.Stop();
            TripleRings.Visibility = Visibility.Collapsed;
        }

        private void TripleTick(object sender, object args)
        {
            if (m_tripleAid == null || m_viewModel.VideoInfo?.Aid != m_tripleAid || !IsLoaded ||
                Visibility != Visibility.Visible || LikeArea.ActualWidth <= 0 || LikeArea.ActualHeight <= 0)
            {
                StopTripleGesture();
                return;
            }
            if (m_triplePointer?.PointerDeviceType == PointerDeviceType.Mouse)
            {
                var window = Window.Current.CoreWindow;
                var screen = window.PointerPosition;
                if (!InsideLikeArea(new Point(screen.X - m_likeOrigin.X, screen.Y - m_likeOrigin.Y)) ||
                    (window.GetKeyState(Windows.System.VirtualKey.LeftButton) & CoreVirtualKeyStates.Down) == 0)
                {
                    EndTriplePress(false);
                    return;
                }
            }
            var completed = m_triplePress.Advance(m_tripleClock.Elapsed.TotalMilliseconds);
            if (m_triplePress.Finished)
            {
                HideTripleRings();
                if (completed && m_triplePointer != null) m_viewModel.DoTriple();
                return;
            }
            if (m_triplePress.Progress == 0) return;
            if (TripleRings.Visibility != Visibility.Visible)
            {
                if (m_viewModel.HasTriple || m_viewModel.TripleBusy)
                {
                    if (m_viewModel.HasTriple) NotificationShowExtensions.ShowMessageToast("已完成三连");
                    StopTripleGesture();
                    return;
                }
                TripleRings.Visibility = Visibility.Visible;
                PositionRing(LikeRing, NormalLike, AccentLike);
                PositionRing(FavRing, BtnFav, AccentFav);
                PositionRing(CoinRing, NormalCoin, AccentCoin);
            }
            // Circumference of a 28 DIP centreline measured in 2 DIP stroke units.
            LikeRing.StrokeDashOffset = FavRing.StrokeDashOffset = CoinRing.StrokeDashOffset =
                14 * Math.PI * (1 - m_triplePress.Progress);
        }

        private void PositionRing(Ellipse ring, AppBarButton normal, AppBarButton active)
        {
            var icon = (normal.Visibility == Visibility.Visible ? normal : active).Icon;
            var center = icon.TransformToVisual(TripleRings).TransformPoint(new Point(icon.ActualWidth / 2, icon.ActualHeight / 2));
            Canvas.SetLeft(ring, center.X - ring.Width / 2);
            Canvas.SetTop(ring, center.Y - ring.Height / 2);
            ring.RenderTransform = new CompositeTransform { Rotation = -90, ScaleY = -1 };
        }
    }
}
