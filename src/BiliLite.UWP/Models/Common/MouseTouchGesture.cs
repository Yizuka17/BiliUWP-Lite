using System;

namespace BiliLite.Models.Common
{
    internal enum MouseTouchStep { None, Down, Update, Up, Cancel }

    internal sealed class MouseTouchGesture
    {
        public bool Active { get; private set; }
        public int X { get; private set; }
        public int Y { get; private set; }

        // CoreWindow reports DIPs relative to the primary monitor. Touch injection
        // uses the whole virtual desktop, whose origin is already in physical pixels.
        public static int VirtualPixel(double screenDip, double scale, int desktopOrigin) =>
            checked((int)Math.Round(screenDip * scale) - desktopOrigin);

        public MouseTouchStep Sample(int x, int y)
        {
            if (Active && x == X && y == Y) return MouseTouchStep.None;
            var step = Active ? MouseTouchStep.Update : MouseTouchStep.Down;
            X = x;
            Y = y;
            Active = true;
            return step;
        }

        public MouseTouchStep End(bool canceled)
        {
            if (!Active) return MouseTouchStep.None;
            Active = false;
            return canceled ? MouseTouchStep.Cancel : MouseTouchStep.Up;
        }
    }
}
