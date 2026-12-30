using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using Windows.System;
using Windows.UI.Composition;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Hosting;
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
            public Visual RollingVisual;
            public double From;
            public double To;

            public double RollingX(TimeSpan now) => Interpolate(From, To, now - StartedAt, Duration);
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
            frameRateLimit = limit;
            var now = animationClock.Elapsed;
            foreach (var animation in animations.Values.ToArray())
            {
                // 暂停中切换电源模式时，旧 Storyboard 不能在恢复后继续运行。
                if (animationPaused && !animation.StoryboardStarted) continue;
                StopMovement(animation);
                StartMovement(animation, now);
            }
            UpdateFrameTimer();
        }

        private void StopMovement(ActiveAnimation animation)
        {
            if (animation.StoryboardStarted) animation.Storyboard.Stop();
            animation.StoryboardStarted = false;
            if (animation.RollingVisual == null) return;
            animation.RollingVisual.StopAnimation("Translation");
            animation.RollingVisual.Properties.InsertVector3("Translation", Vector3.Zero);
            animation.RollingVisual = null;
        }

        private void StartMovement(ActiveAnimation animation, TimeSpan now)
        {
            var time = now - animation.StartedAt;
            if (time >= animation.Duration)
            {
                FinishAnimation(animation);
                return;
            }
            if (animationPaused || frameRateLimit < 60)
            {
                if (!animationPaused && animation.Layer == grid_Scroll)
                    StartSteppedMovement(animation, now);
                else
                    animation.Sample?.Invoke(time);
                return;
            }
            animation.Storyboard.Begin();
            animation.StoryboardStarted = true;
            if (time > TimeSpan.Zero) animation.Storyboard.SeekAlignedToLastTick(time);
        }

        private void StartSteppedMovement(ActiveAnimation animation, TimeSpan now)
        {
            // 合成器负责限帧位移，UI 线程只在入场、变速和离场时处理滚动弹幕。
            var item = animation.Item;
            var transform = (Windows.UI.Xaml.Media.TranslateTransform)item.RenderTransform;
            transform.X = 0;
            ElementCompositionPreview.SetIsTranslationEnabled(item, true);
            var visual = ElementCompositionPreview.GetElementVisual(item);
            animation.RollingVisual = visual;
            var remaining = animation.Duration - (now - animation.StartedAt);
            var steps = Math.Max(1, (int)(remaining.TotalSeconds * frameRateLimit));
            var compositor = visual.Compositor;
            using (var movement = compositor.CreateVector3KeyFrameAnimation())
            using (var easing = compositor.CreateStepEasingFunction(steps))
            {
                movement.Duration = remaining;
                movement.InsertKeyFrame(0, new Vector3((float)animation.RollingX(now), 0, 0));
                movement.InsertKeyFrame(1, new Vector3((float)animation.To, 0, 0), easing);
                visual.StartAnimation("Translation", movement);
            }
        }

        private ActiveAnimation StartAnimation(Storyboard storyboard, Grid item, Panel layer, TimeSpan duration,
            Action<TimeSpan> sample, double from = 0, double to = 0)
        {
            var animation = new ActiveAnimation
            {
                Storyboard = storyboard,
                Item = item,
                Layer = layer,
                StartedAt = animationClock.Elapsed,
                Duration = duration,
                Sample = sample,
                From = from,
                To = to
            };
            animations.Add(storyboard, animation);
            storyboard.Completed += (_, __) => FinishAnimation(animation);
            StartMovement(animation, animation.StartedAt);
            UpdateFrameTimer();
            return animation;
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
                StopMovement(animation);
                storyboard.Duration = new Duration(duration);
                storyboard.Children[0].Duration = storyboard.Duration;
                StartMovement(animation, now);
            }
            UpdateFrameTimer();
        }

        private ActiveAnimation StartRollingAnimation(Grid item, double measuredWidth)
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
            return StartAnimation(storyboard, item, grid_Scroll, duration,
                time => transform.X = Interpolate(from, to, time, rollingDuration), from, to);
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
            StopMovement(animation);
            if (animation.Layer == grid_Scroll)
                rollingRows[Grid.GetRow(animation.Item)].Remove(animation);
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
            if (animations.Values.All(animation => animation.Layer != canvas))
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
                else if (animation.Layer == canvas && canvas.Visibility == Visibility.Visible)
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
            foreach (var animation in animations.Values)
            {
                if (animation.StoryboardStarted) animation.Storyboard.Pause();
                else if (animation.RollingVisual != null)
                {
                    StopMovement(animation);
                    animation.Sample(animationClock.Elapsed - animation.StartedAt);
                }
            }
        }

        private void ResumeAnimations()
        {
            if (!animationPaused) return;
            animationPaused = false;
            animationClock.Start();
            var now = animationClock.Elapsed;
            foreach (var animation in animations.Values.ToArray())
            {
                if (animation.StoryboardStarted) animation.Storyboard.Resume();
                else StartMovement(animation, now);
            }
            UpdateFrameTimer();
        }

        private void ClearAnimations()
        {
            clearGeneration++;
            frameTimer?.Stop();
            foreach (var animation in animations.Values.ToArray())
                StopMovement(animation);
            animations.Clear();
            rollingRows.Clear();
            fixedRows.Clear();
        }
    }
}
