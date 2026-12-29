using System;

namespace BiliLite.Models.Common
{
    internal enum MouseTouchMode { Pending, Holding, Vertical, Horizontal, Canceled }

    internal sealed class MouseTouchGesture
    {
        private const double DragThreshold = 12;
        private readonly bool m_horizontal;
        private readonly bool m_vertical;

        public MouseTouchGesture(bool horizontal, bool vertical)
        {
            m_horizontal = horizontal;
            m_vertical = vertical;
        }

        public MouseTouchMode Mode { get; private set; }

        // CoreWindow reports DIPs relative to the primary monitor. Touch injection
        // uses the whole virtual desktop, whose origin is already in physical pixels.
        public static int VirtualPixel(double screenDip, double scale, int desktopOrigin) =>
            checked((int)Math.Round(screenDip * scale) - desktopOrigin);

        public bool TryHold(long elapsedMilliseconds)
        {
            if (Mode != MouseTouchMode.Pending || elapsedMilliseconds < 600) return false;
            Mode = MouseTouchMode.Holding;
            return true;
        }

        public void Move(double dx, double dy)
        {
            if (Mode != MouseTouchMode.Pending) return;
            if (Math.Max(Math.Abs(dx), Math.Abs(dy)) < DragThreshold) return;
            if (Math.Abs(dx) >= Math.Abs(dy))
                Mode = m_horizontal ? MouseTouchMode.Horizontal : MouseTouchMode.Canceled;
            else
                Mode = m_vertical ? MouseTouchMode.Vertical : MouseTouchMode.Canceled;
        }
    }
}
