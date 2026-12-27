using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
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
        private DispatcherTimer frameTimer;
        private bool animationPaused;
        private int frameRateLimit = 60;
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
                    if (limited)
                    {
                        animation.Storyboard.Stop();
                        animation.StoryboardStarted = false;
                        animation.Sample?.Invoke(animationClock.Elapsed - animation.StartedAt);
                    }
                    else
                    {
                        var time = animationClock.Elapsed - animation.StartedAt;
                        if (time >= animation.Duration) FinishAnimation(animation);
                        else
                        {
                            animation.Storyboard.Begin();
                            animation.StoryboardStarted = true;
                            animation.Storyboard.SeekAlignedToLastTick(time);
                            if (animationPaused) animation.Storyboard.Pause();
                        }
                    }
                }
            }
            UpdateFrameTimer();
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
            if (frameRateLimit < 60)
            {
                sample?.Invoke(TimeSpan.Zero);
            }
            else
            {
                storyboard.Begin();
                animation.StoryboardStarted = true;
                if (animationPaused) storyboard.Pause();
            }
            UpdateFrameTimer();
        }

        private void StartRollingAnimation(Grid item)
        {
            var transform = (Windows.UI.Xaml.Media.TranslateTransform)item.RenderTransform;
            double from = transform.X;
            double to = -item.DesiredSize.Width;
            var duration = TimeSpan.FromSeconds(DanmakuDuration);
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
                time => transform.X = Interpolate(from, to, time, duration));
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
                frameTimer = new DispatcherTimer();
                frameTimer.Tick += SampleAnimations;
            }
            var interval = TimeSpan.FromSeconds(1.0 / frameRateLimit);
            if (animations.Values.All(animation => animation.Sample == null))
            {
                var now = animationClock.Elapsed;
                var untilNextExpiry = animations.Values.Min(animation =>
                    animation.Duration - (now - animation.StartedAt));
                if (untilNextExpiry > interval) interval = untilNextExpiry;
            }
            if (frameTimer.Interval != interval) frameTimer.Interval = interval;
            if (!frameTimer.IsEnabled) frameTimer.Start();
        }

        private readonly List<ActiveAnimation> expiredAnimations = new List<ActiveAnimation>();

        private void SampleAnimations(object sender, object args)
        {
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
                foreach (var animation in animations.Values) animation.Storyboard.Resume();
            UpdateFrameTimer();
        }

        private void ClearAnimations()
        {
            clearGeneration++;
            frameTimer?.Stop();
            foreach (var animation in animations.Values.ToArray())
                if (animation.StoryboardStarted) animation.Storyboard.Stop();
            animations.Clear();
        }
    }
}
