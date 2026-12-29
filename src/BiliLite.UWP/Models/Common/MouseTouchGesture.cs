using System;

namespace BiliLite.Models.Common
{
    internal enum MouseTouchMode { Pending, Holding, Vertical, Horizontal, Canceled }

    internal sealed class MouseTouchGesture
    {
        private const double DragThreshold = 8;
        internal const double RefreshThreshold = 80;
        private readonly double? m_initialX;
        private readonly double? m_initialY;

        public MouseTouchGesture(double? horizontalOffset, double? verticalOffset)
        {
            m_initialX = horizontalOffset;
            m_initialY = verticalOffset;
        }

        public MouseTouchMode Mode { get; private set; }
        public double Offset { get; private set; }
        public double Pull { get; private set; }
        public bool Ready => Pull >= RefreshThreshold;

        public void Hold()
        {
            if (Mode == MouseTouchMode.Pending) Mode = MouseTouchMode.Holding;
        }

        public void Move(double dx, double dy)
        {
            if (Mode == MouseTouchMode.Pending || Mode == MouseTouchMode.Holding)
            {
                if (Math.Max(Math.Abs(dx), Math.Abs(dy)) < DragThreshold) return;
                if (Math.Abs(dx) >= Math.Abs(dy))
                    Mode = m_initialX.HasValue ? MouseTouchMode.Horizontal : MouseTouchMode.Canceled;
                else
                    Mode = m_initialY.HasValue ? MouseTouchMode.Vertical : MouseTouchMode.Canceled;
            }

            if (Mode == MouseTouchMode.Horizontal) Offset = Math.Max(0, m_initialX.Value - dx);
            if (Mode != MouseTouchMode.Vertical) return;
            Offset = Math.Max(0, m_initialY.Value - dy);
            // Returning to the top from the middle of a list shouldn't refresh it.
            Pull = m_initialY.Value <= 0.5 ? Math.Max(0, dy) : 0;
        }
    }
}
