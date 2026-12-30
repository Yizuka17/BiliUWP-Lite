using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media.Animation;

namespace NSDanmaku.Controls
{
    public sealed partial class Danmaku
    {
        private sealed class ActiveAnimation
        {
            public Storyboard Storyboard;
            public Grid Item;
            public Panel Layer;
            public TimeSpan StartedAt;
            public TimeSpan Duration;
            public Action<TimeSpan> Sample;
            public bool StoryboardStarted;
        }

        private readonly Stopwatch animationClock = Stopwatch.StartNew();
        private readonly Dictionary<Storyboard, ActiveAnimation> animations =
            new Dictionary<Storyboard, ActiveAnimation>();
        private DispatcherQueueTimer frameTimer;
        private bool animationPaused;
        private int frameRateLimit = 60;
        private TimeSpan rollingDuration = TimeSpan.FromSeconds(10);
        private int clearGeneration;

        public void SetFrameRateLimit(int framesPerSecond)
        {
            int limit = Math.Max(1, Math.Min(60, framesPerSecond));
            if (frameRateLimit == limit) return;
            bool wasLimited = frameRateLimit < 60;
            frameRateLimit = limit;
            bool limited = frameRateLimit < 60;
            if (wasLimited != limited)
            {
                foreach (var animation in animations.Values.ToArray())
                {
                    if (limited || animationPaused)
                    {
                        if (animation.StoryboardStarted) animation.Storyboard.Stop();
                        animation.StoryboardStarted = false;
                        animation.Sample?.Invoke(animationClock.Elapsed - animation.StartedAt);
                    }
                    else StartStoryboardAtCurrentTime(animation);
                }
            }
            UpdateFrameTimer();
        }

        private void StartStoryboardAtCurrentTime(ActiveAnimation animation)
        {
            var time = animationClock.Elapsed - animation.StartedAt;
            if (time >= animation.Duration)
            {
                FinishAnimation(animation);
                return;
            }
            animation.Storyboard.Begin();
            animation.StoryboardStarted = true;
            animation.Storyboard.SeekAlignedToLastTick(time);
        }

        private void StartAnimation(Storyboard storyboard, Grid item, Panel layer, TimeSpan duration, Action<TimeSpan> sample)
        {
            var animation = new ActiveAnimation
            {
                Storyboard = storyboard,
                Item = item,
                Layer = layer,
                StartedAt = animationClock.Elapsed,
                Duration = duration,
                Sample = sample
            };
            animations.Add(storyboard, animation);
            storyboard.Completed += (_, __) => FinishAnimation(animation);
            if (frameRateLimit < 60 || animationPaused)
            {
                sample?.Invoke(TimeSpan.Zero);
            }
            else
            {
                storyboard.Begin();
                animation.StoryboardStarted = true;
            }
            UpdateFrameTimer();
        }

        private void UpdateRollingDuration(TimeSpan duration)
        {
            if (rollingDuration == duration) return;
            rollingDuration = duration;
            var now = animationClock.Elapsed;
            foreach (var animation in animations.Values.ToArray())
            {
                if (animation.Layer != grid_Scroll) continue;
                // 保留已走过的比例，调速和改变播放倍速都不重置位置。
                var elapsed = now - animation.StartedAt;
                if (elapsed >= animation.Duration)
                {
                    FinishAnimation(animation);
                    continue;
                }
                var progress = elapsed.TotalSeconds / animation.Duration.TotalSeconds;
                var offset = TimeSpan.FromTicks((long)(duration.Ticks * progress));
                animation.StartedAt = now - offset;
                animation.Duration = duration;
                var storyboard = animation.Storyboard;
                if (animation.StoryboardStarted) storyboard.Stop();
                animation.StoryboardStarted = false;
                storyboard.Duration = new Duration(duration);
                storyboard.Children[0].Duration = storyboard.Duration;
                // 暂停时立即 Begin + Pause 会停在屏外的起点，恢复时再启动合成动画。
                if (frameRateLimit >= 60 && !animationPaused) StartStoryboardAtCurrentTime(animation);
                else animation.Sample(offset);
            }
        }

        private void StartRollingAnimation(Grid item, double measuredWidth)
        {
            var transform = (Windows.UI.Xaml.Media.TranslateTransform)item.RenderTransform;
            double from = transform.X;
            double to = -measuredWidth;
            var duration = rollingDuration;
            var movement = new DoubleAnimation
            {
                From = from,
                To = to,
                Duration = new Duration(duration)
            };
            var storyboard = new Storyboard { Duration = new Duration(duration) };
            storyboard.Children.Add(movement);
            Storyboard.SetTarget(movement, transform);
            Storyboard.SetTargetProperty(movement, "X");
            StartAnimation(storyboard, item, grid_Scroll, duration,
                time => transform.X = Interpolate(from, to, time, rollingDuration));
        }

        private static double Interpolate(double from, double to, TimeSpan elapsed, TimeSpan duration)
        {
            if (duration <= TimeSpan.Zero) return to;
            var progress = Math.Max(0, Math.Min(1, elapsed.TotalMilliseconds / duration.TotalMilliseconds));
            return from + (to - from) * progress;
        }

        private void FinishAnimation(ActiveAnimation animation)
        {
            if (!animations.Remove(animation.Storyboard)) return;
            if (animation.StoryboardStarted) animation.Storyboard.Stop();
            if (animation.Layer == grid_Scroll)
                rollingRows[Grid.GetRow(animation.Item)].Remove(animation.Item);
            else if (animation.Layer == grid_Top || animation.Layer == grid_Bottom)
                fixedRows.Remove(Grid.GetRow(animation.Item));
            animation.Layer.Children.Remove(animation.Item);
            animation.Item.Children.Clear();
            UpdateFrameTimer();
        }

        private void UpdateFrameTimer()
        {
            if (animationPaused || frameRateLimit >= 60 || animations.Count == 0)
            {
                frameTimer?.Stop();
                return;
            }
            if (frameTimer == null)
            {
                // XAML DispatcherTimer 在低刷新率下可能每两次渲染才触发一次。
                frameTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();
                frameTimer.IsRepeating = true;
                frameTimer.Tick += SampleAnimations;
            }
            var interval = TimeSpan.FromTicks(TimeSpan.TicksPerSecond / frameRateLimit);
            if (animations.Values.All(animation => animation.Sample == null))
            {
                var now = animationClock.Elapsed;
                var untilNextExpiry = animations.Values.Min(animation =>
                    animation.Duration - (now - animation.StartedAt));
                if (untilNextExpiry > interval) interval = untilNextExpiry;
            }
            // 修改 Interval 不会提前已排队的 Tick。固定弹幕等待期间有滚动弹幕进入时要重新计时。
            if (frameTimer.Interval != interval)
            {
                frameTimer.Stop();
                frameTimer.Interval = interval;
            }
            if (!frameTimer.IsRunning) frameTimer.Start();
        }

        private readonly List<ActiveAnimation> expiredAnimations = new List<ActiveAnimation>();

        private void SampleAnimations(DispatcherQueueTimer sender, object args)
        {
            if (animationPaused || frameRateLimit >= 60) return;
            var now = animationClock.Elapsed;
            foreach (var animation in animations.Values)
            {
                var time = now - animation.StartedAt;
                if (time >= animation.Duration)
                    expiredAnimations.Add(animation);
                else if (animation.Layer.Visibility == Visibility.Visible)
                    animation.Sample?.Invoke(time);
            }
            foreach (var animation in expiredAnimations) FinishAnimation(animation);
            expiredAnimations.Clear();
        }

        private void PauseAnimations()
        {
            if (animationPaused) return;
            animationPaused = true;
            animationClock.Stop();
            frameTimer?.Stop();
            if (frameRateLimit >= 60)
                foreach (var animation in animations.Values) animation.Storyboard.Pause();
        }

        private void ResumeAnimations()
        {
            if (!animationPaused) return;
            animationPaused = false;
            animationClock.Start();
            if (frameRateLimit >= 60)
            {
                foreach (var animation in animations.Values.ToArray())
                {
                    if (animation.StoryboardStarted) animation.Storyboard.Resume();
                    else StartStoryboardAtCurrentTime(animation);
                }
            }
            UpdateFrameTimer();
        }

        private void ClearAnimations()
        {
            clearGeneration++;
            frameTimer?.Stop();
            foreach (var animation in animations.Values.ToArray())
                if (animation.StoryboardStarted) animation.Storyboard.Stop();
            animations.Clear();
            rollingRows.Clear();
            fixedRows.Clear();
        }
    }
}
