using System;

namespace BiliLite.Models.Common.Video
{
    // All times are elapsed milliseconds from pointer down, independent of the display rate.
    internal sealed class TriplePress
    {
        private const double Delay = 255;
        private const double Duration = 1200;
        private const double ReverseDuration = 400;
        private double m_position;
        private double? m_releasedAt;
        private double m_releasePosition;

        public bool Finished { get; private set; }
        public bool Reversing => m_releasedAt.HasValue;
        public double Progress => m_position * m_position * (3 - 2 * m_position);

        // Returns true exactly once, only while still held at the end of the animation.
        public bool Advance(double elapsed)
        {
            if (Finished) return false;
            if (Reversing)
            {
                m_position = Math.Max(0, m_releasePosition - (elapsed - m_releasedAt.Value) / ReverseDuration);
                Finished = m_position == 0;
                return false;
            }
            m_position = Math.Max(0, Math.Min(1, (elapsed - Delay) / Duration));
            Finished = m_position >= 1;
            return Finished;
        }

        // A canceled pointer never produces a like, even during the initial tap window.
        public bool Release(double elapsed, bool inside)
        {
            if (Finished || Reversing) return false;
            m_releasedAt = elapsed;
            m_releasePosition = m_position;
            Finished = m_position == 0;
            return inside && elapsed < Delay;
        }
    }
}
