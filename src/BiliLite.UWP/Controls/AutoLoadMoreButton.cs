using System;
using Windows.Foundation;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace BiliLite.Controls
{
    // The footer is the loading sentinel. Keep the button available for retry after an error.
    public sealed class AutoLoadMoreButton : HyperlinkButton
    {
        private bool m_entered;
        private bool m_queued;
        private ScrollViewer m_viewport;
        public event RoutedEventHandler AutomaticLoad;

        public bool Loading { get => (bool)GetValue(LoadingProperty); set => SetValue(LoadingProperty, value); }
        public static readonly DependencyProperty LoadingProperty = DependencyProperty.Register(nameof(Loading), typeof(bool), typeof(AutoLoadMoreButton), new PropertyMetadata(false, StateChanged));
        public bool LoadFailed { get => (bool)GetValue(LoadFailedProperty); set => SetValue(LoadFailedProperty, value); }
        public static readonly DependencyProperty LoadFailedProperty = DependencyProperty.Register(nameof(LoadFailed), typeof(bool), typeof(AutoLoadMoreButton), new PropertyMetadata(false, StateChanged));
        private static void StateChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args) => ((AutoLoadMoreButton)sender).CheckViewport();

        public AutoLoadMoreButton()
        {
            Loaded += (_, __) => CheckViewport();
            SizeChanged += (_, __) => CheckViewport();
            Unloaded += (_, __) =>
            {
                if (m_viewport != null)
                {
                    m_viewport.ViewChanged -= ViewportChanged;
                    m_viewport.SizeChanged -= ViewportSizeChanged;
                    m_viewport = null;
                }
                m_entered = false;
            };
            RegisterPropertyChangedCallback(VisibilityProperty, (_, __) => {
                if (Visibility != Visibility.Visible) m_entered = false;
                else CheckViewport();
            });
        }

        private void ViewportChanged(object sender, ScrollViewerViewChangedEventArgs e)
        {
            if (!e.IsIntermediate) CheckViewport();
        }

        private void ViewportSizeChanged(object sender, SizeChangedEventArgs e) => CheckViewport();

        private async void CheckViewport()
        {
            if (m_queued || Loading || LoadFailed || !IsLoaded || !IsEnabled || ActualHeight <= 0) return;
            for (DependencyObject node = this; node != null; node = VisualTreeHelper.GetParent(node))
            {
                if (node is UIElement element && element.Visibility != Visibility.Visible) { m_entered = false; return; }
                if (m_viewport == null && node is ScrollViewer scroll && scroll.VerticalScrollMode != ScrollMode.Disabled)
                {
                    m_viewport = scroll;
                    scroll.ViewChanged += ViewportChanged;
                    scroll.SizeChanged += ViewportSizeChanged;
                }
            }
            var viewport = m_viewport;
            if (viewport == null || viewport.ViewportHeight <= 0) return;
            Rect bounds;
            try { bounds = TransformToVisual(viewport).TransformBounds(new Rect(0, 0, ActualWidth, ActualHeight)); }
            catch (InvalidOperationException) { return; }
            var inside = bounds.Bottom >= 0 && bounds.Top <= viewport.ViewportHeight + 100;
            if (!inside) { m_entered = false; return; }
            if (m_entered) return;
            m_entered = true;
            m_queued = true;
            try { await Dispatcher.RunAsync(CoreDispatcherPriority.Low, () => {
                m_queued = false;
                if (IsLoaded && IsEnabled && !Loading && !LoadFailed && Visibility == Visibility.Visible)
                {
                    if (AutomaticLoad != null) AutomaticLoad(this, new RoutedEventArgs());
                    else if (Command?.CanExecute(CommandParameter) == true) Command.Execute(CommandParameter);
                }
                else m_entered = false;
            }); }
            catch (OperationCanceledException) { m_queued = false; m_entered = false; }
        }
    }
}
