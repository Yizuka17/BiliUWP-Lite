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
    // One physical left-button press maps to one Windows touch contact. The ScrollViewer
    // and RefreshContainer own manipulation, inertia, pull feedback and refresh decisions.
    internal sealed class MouseTouchContact
    {
        private static readonly ILogger s_logger = GlobalLogger.FromCurrentType();
        private const Options Contact = Options.InRange | Options.InContact;
        private const int SM_XVIRTUALSCREEN = 76, SM_YVIRTUALSCREEN = 77;
        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int index);
        private const int SM_CXDRAG = 68, SM_CYDRAG = 69;
        private int m_left, m_top;
        private InjectedInputPoint m_start;
        private int m_dragWidth, m_dragHeight;
        public bool Active => m_contact.Active;
        public bool OutsideClickBounds => Math.Abs(m_contact.X - m_start.PositionX) >= m_dragWidth ||
                                          Math.Abs(m_contact.Y - m_start.PositionY) >= m_dragHeight;
        private readonly CoreWindow m_window = Window.Current.CoreWindow;
        private readonly DisplayInformation m_display = DisplayInformation.GetForCurrentView();
        private Rect m_bounds;
        private double m_scale;
        private readonly InjectedInputTouchInfo[] m_frame = { new InjectedInputTouchInfo() };
        private InputInjector m_injector;
        private readonly MouseTouchGesture m_contact = new MouseTouchGesture();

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
        }

        public bool Move(Point current)
        {
            try
            {
                if (!m_contact.Active)
                {
                    m_bounds = m_window.Bounds;
                    m_scale = m_display.RawPixelsPerViewPixel;
                    m_left = GetSystemMetrics(SM_XVIRTUALSCREEN);
                    m_top = GetSystemMetrics(SM_YVIRTUALSCREEN);
                }
                if (!InWindow(current)) return false;
                var pixel = Pixel(current);
                if (!m_contact.Active)
                {
                    m_start = pixel;
                    m_dragWidth = Math.Max(1, GetSystemMetrics(SM_CXDRAG));
                    m_dragHeight = Math.Max(1, GetSystemMetrics(SM_CYDRAG));
                    // Keep the device alive between gestures. Tearing it down on UP
                    // can interrupt the native manipulation before the next drag.
                    if (m_injector == null)
                    {
                        m_injector = InputInjector.TryCreate();
                        if (m_injector == null) return false;
                        m_injector.InitializeTouchInjection(InjectedInputVisualizationMode.None);
                    }
                }
                var step = m_contact.Sample(pixel.PositionX, pixel.PositionY);
                if (step == MouseTouchStep.Down) Send(pixel, Options.New | Options.PointerDown | Contact);
                else if (step == MouseTouchStep.Update) Send(pixel, Options.Update | Contact);
                return true;
            }
            catch (Exception ex)
            {
                s_logger.Warn("鼠标转触摸失败", ex);
                Close();
                return false;
            }
        }

        public void End(bool canceled)
        {
            var step = m_contact.End(canceled);
            if (step == MouseTouchStep.None) return;
            try
            {
                // Windows requires UP at the last UPDATE position, even when canceling.
                var pixel = new InjectedInputPoint { PositionX = m_contact.X, PositionY = m_contact.Y };
                Send(pixel, step == MouseTouchStep.Cancel ? Options.PointerUp | Options.Canceled : Options.PointerUp);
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
