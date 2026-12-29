using System;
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
        private readonly CoreWindow m_window = Window.Current.CoreWindow;
        private readonly DisplayInformation m_display = DisplayInformation.GetForCurrentView();
        private readonly Rect m_bounds;
        private readonly double m_scale;
        private readonly InjectedInputTouchInfo[] m_frame = { new InjectedInputTouchInfo() };
        private InputInjector m_injector;
        private InjectedInputPoint m_lastPixel;
        private bool m_down;

        public MouseTouchContact()
        {
            m_bounds = m_window.Bounds;
            m_scale = m_display.RawPixelsPerViewPixel;
        }

        private bool InWindow(Point screen) =>
            m_window.Visible && m_window.ActivationMode == CoreWindowActivationMode.ActivatedInForeground &&
            m_window.Bounds == m_bounds && m_display.RawPixelsPerViewPixel == m_scale &&
            screen.X >= m_bounds.Left && screen.X < m_bounds.Right &&
            screen.Y >= m_bounds.Top && screen.Y < m_bounds.Bottom;

        private InjectedInputPoint Pixel(Point screen) => new InjectedInputPoint
        {
            PositionX = (int)Math.Round(screen.X * m_scale),
            PositionY = (int)Math.Round(screen.Y * m_scale)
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

        public bool Move(Point start, Point current)
        {
            if (!InWindow(start) || !InWindow(current)) return false;
            try
            {
                if (!m_down)
                {
                    m_injector = InputInjector.TryCreate();
                    if (m_injector == null) return false;
                    m_injector.InitializeTouchInjection(InjectedInputVisualizationMode.None);
                    Send(Pixel(start), Options.New | Options.PointerDown | Contact);
                    m_down = true;
                }
                var pixel = Pixel(current);
                if (pixel.PositionX != m_lastPixel.PositionX || pixel.PositionY != m_lastPixel.PositionY)
                    Send(pixel, Options.Update | Contact);
                return true;
            }
            catch (Exception ex)
            {
                s_logger.Warn("鼠标拖动转触摸失败", ex);
                return false;
            }
        }

        public void End(bool canceled)
        {
            if (m_injector == null) return;
            try
            {
                // Windows requires UP at the last UPDATE position, even when canceling.
                if (m_down) Send(m_lastPixel, canceled ? Options.PointerUp | Options.Canceled : Options.PointerUp);
            }
            catch (Exception ex) { s_logger.Warn("结束模拟触摸失败", ex); }
            finally
            {
                try { m_injector.UninitializeTouchInjection(); }
                catch (Exception ex) { s_logger.Warn("释放模拟触摸失败", ex); }
                m_injector = null;
                m_down = false;
            }
        }
    }
}
