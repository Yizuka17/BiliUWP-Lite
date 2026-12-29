using System;
using System.Runtime.InteropServices;
using BiliLite.Models.Common;
using BiliLite.Services;
using Windows.Foundation;
using Windows.Graphics.Display;
using Windows.UI.Core;
using Windows.UI.Input.Preview.Injection;
using Windows.UI.Xaml;
using Options = Windows.UI.Input.Preview.Injection.InjectedInputPointerOptions;

namespace BiliLite.Controls
{
    // One physical left-button drag maps to one Windows touch contact. The ScrollViewer
    // and RefreshContainer own manipulation, inertia, pull feedback and refresh decisions.
    internal sealed class MouseTouchContact
    {
        private static readonly ILogger s_logger = GlobalLogger.FromCurrentType();
        private const Options Contact = Options.InRange | Options.InContact;
        private const int SM_XVIRTUALSCREEN = 76, SM_YVIRTUALSCREEN = 77;
        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int index);
        private int m_left, m_top;
        private readonly CoreWindow m_window = Window.Current.CoreWindow;
        private readonly DisplayInformation m_display = DisplayInformation.GetForCurrentView();
        private Rect m_bounds;
        private double m_scale;
        private readonly InjectedInputTouchInfo[] m_frame = { new InjectedInputTouchInfo() };
        private InputInjector m_injector;
        private InjectedInputPoint m_lastPixel;
        private Point m_downPosition;
        private bool m_awaitingDown;
        private bool m_updated;
        public bool Active { get; private set; }

        public bool IsFirstContact(Point client)
        {
            if (!Active || !m_awaitingDown || Math.Abs(client.X - m_downPosition.X) > 1 ||
                Math.Abs(client.Y - m_downPosition.Y) > 1) return false;
            m_awaitingDown = false;
            return true;
        }

        private bool InWindow(Point screen) =>
            m_window.Visible && m_window.ActivationMode == CoreWindowActivationMode.ActivatedInForeground &&
            m_window.Bounds == m_bounds && m_display.RawPixelsPerViewPixel == m_scale &&
            screen.X >= m_bounds.Left && screen.X < m_bounds.Right &&
            screen.Y >= m_bounds.Top && screen.Y < m_bounds.Bottom;

        private InjectedInputPoint Pixel(Point screen) => new InjectedInputPoint
        {
            PositionX = MouseTouchGesture.VirtualPixel(screen.X, m_scale, m_left),
            PositionY = MouseTouchGesture.VirtualPixel(screen.Y, m_scale, m_top)
        };

        private void Send(InjectedInputPoint pixel, Options options)
        {
            m_frame[0].PointerInfo = new InjectedInputPointerInfo
            {
                PointerId = 1,
                PixelLocation = pixel,
                PointerOptions = options
            };
            m_injector.InjectTouchInput(m_frame);
            m_lastPixel = pixel;
        }

        public bool Move(Point current)
        {
            try
            {
                if (!Active)
                {
                    m_bounds = m_window.Bounds;
                    m_scale = m_display.RawPixelsPerViewPixel;
                    m_left = GetSystemMetrics(SM_XVIRTUALSCREEN);
                    m_top = GetSystemMetrics(SM_YVIRTUALSCREEN);
                }
                if (!InWindow(current)) return false;
                var pixel = Pixel(current);
                if (!Active)
                {
                    // Keep the device alive between gestures. Tearing it down on UP
                    // can interrupt the native manipulation before the next drag.
                    if (m_injector == null)
                    {
                        m_injector = InputInjector.TryCreate();
                        if (m_injector == null) return false;
                        m_injector.InitializeTouchInjection(InjectedInputVisualizationMode.None);
                    }
                    // Start here, without replaying the earlier mouse-down coordinate.
                    m_downPosition = new Point(current.X - m_bounds.Left, current.Y - m_bounds.Top);
                    m_awaitingDown = true;
                    Send(pixel, Options.New | Options.PointerDown | Contact);
                    Active = true;
                    m_updated = false;
                    return true;
                }
                if (pixel.PositionX != m_lastPixel.PositionX || pixel.PositionY != m_lastPixel.PositionY)
                {
                    Send(pixel, Options.Update | Contact);
                    m_updated = true;
                }
                return true;
            }
            catch (Exception ex)
            {
                s_logger.Warn("鼠标拖动转触摸失败", ex);
                Close();
                return false;
            }
        }

        public void End(bool canceled)
        {
            if (!Active) return;
            Active = false;
            try
            {
                // Windows requires UP at the last UPDATE position, even when canceling.
                Send(m_lastPixel, canceled || !m_updated ? Options.PointerUp | Options.Canceled : Options.PointerUp);
            }
            catch (Exception ex) { s_logger.Warn("结束模拟触摸失败", ex); }
        }

        public void Close()
        {
            End(true);
            try { m_injector?.UninitializeTouchInjection(); }
            catch (Exception ex) { s_logger.Warn("释放模拟触摸失败", ex); }
            m_injector = null;
        }
    }
}
