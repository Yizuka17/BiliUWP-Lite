using System;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Windows.Foundation.Collections;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Data;
using Windows.UI.Xaml.Documents;
using Windows.UI.Xaml.Media;
using NavigationView = Microsoft.UI.Xaml.Controls.NavigationView;
using NavigationViewItem = Microsoft.UI.Xaml.Controls.NavigationViewItem;
using NavigationViewItemInvokedEventArgs = Microsoft.UI.Xaml.Controls.NavigationViewItemInvokedEventArgs;

namespace BiliLite.Controls
{
    // Use the same native WinUI top navigation header as HomePage. The Pivot still
    // owns its pages, selection, data templates and swipe behavior.
    public static class PivotIndicatorAnimation
    {
        private sealed class HeaderState
        {
            public NavigationView Navigation;
            public Grid Host;
            public ContentControl NativeHeader;
            public bool Synchronizing;
            public bool External;
            public EventHandler<object> LayoutHandler;
            public RoutedEventHandler HeaderUnloaded;
            public RowDefinition HeaderRow;
            public GridLength HeaderRowHeight;
            public readonly Dictionary<UIElement, (object Opacity, object HitTest)> HiddenHeaderElements = new Dictionary<UIElement, (object, object)>();
            public VectorChangedEventHandler<object> ItemsChanged;
            public long SelectionToken;
            public bool SelectionRefreshQueued;
        }

        private static readonly ConditionalWeakTable<Pivot, HeaderState> States = new ConditionalWeakTable<Pivot, HeaderState>();
        public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
            "Enabled", typeof(bool), typeof(PivotIndicatorAnimation), new PropertyMetadata(false, OnEnabledChanged));

        public static readonly DependencyProperty NavigationHostProperty = DependencyProperty.RegisterAttached(
            "NavigationHost", typeof(NavigationView), typeof(PivotIndicatorAnimation), new PropertyMetadata(null));

        public static NavigationView GetNavigationHost(DependencyObject element) => (NavigationView)element.GetValue(NavigationHostProperty);
        public static void SetNavigationHost(DependencyObject element, NavigationView value) => element.SetValue(NavigationHostProperty, value);

        public static bool GetEnabled(DependencyObject element) => (bool)element.GetValue(EnabledProperty);
        public static void SetEnabled(DependencyObject element, bool value) => element.SetValue(EnabledProperty, value);

        private static void OnEnabledChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
        {
            if (sender is not Pivot pivot) return;
            if ((bool)e.NewValue)
            {
                pivot.Loaded += PivotLoaded;
                pivot.Unloaded += PivotUnloaded;
                pivot.SizeChanged += PivotSizeChanged;
                if (pivot.IsLoaded) Attach(pivot);
            }
            else
            {
                pivot.Loaded -= PivotLoaded;
                pivot.Unloaded -= PivotUnloaded;
                pivot.SizeChanged -= PivotSizeChanged;
                Detach(pivot);
            }
        }

        private static void PivotLoaded(object sender, RoutedEventArgs e) => Attach((Pivot)sender);
        private static void PivotUnloaded(object sender, RoutedEventArgs e) => Detach((Pivot)sender);

        private static void PivotSizeChanged(object sender, SizeChangedEventArgs e)
        {
            var pivot = (Pivot)sender;
            if (!pivot.IsLoaded || e.NewSize.Width <= 0 || e.NewSize.Height <= 0) return;
            if (!States.TryGetValue(pivot, out var state)) Attach(pivot);
            else if (state.External && state.Host == null) HideExternalHeader(pivot, state);
        }

        internal static void EnsureNavigation(Pivot pivot) => Attach(pivot);

        private static void Attach(Pivot pivot)
        {
            if (States.TryGetValue(pivot, out _)) return;
            var external = GetNavigationHost(pivot);
            pivot.ApplyTemplate();
            var header = FindNativeHeader(pivot);
            var host = header == null ? null : VisualTreeHelper.GetParent(header) as Grid;
            if (external == null && host == null) return;
            var navigation = external ?? new NavigationView
            {
                PaneDisplayMode = Microsoft.UI.Xaml.Controls.NavigationViewPaneDisplayMode.Top,
                IsBackButtonVisible = Microsoft.UI.Xaml.Controls.NavigationViewBackButtonVisible.Collapsed,
                IsPaneToggleButtonVisible = false,
                IsSettingsVisible = false,
                IsTitleBarAutoPaddingEnabled = false,
                AlwaysShowHeader = false,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Top,
                Height = header.ActualHeight > 0 ? header.ActualHeight : 48,
                Background = new SolidColorBrush(Windows.UI.Colors.Transparent),
                UseSystemFocusVisuals = false
            };
            var state = new HeaderState { Navigation = navigation, External = external != null };
            States.Add(pivot, state);
            SyncItems(pivot, state);
            navigation.ItemInvoked += NavigationItemInvoked;
            navigation.Tag = pivot;
            state.SelectionToken = pivot.RegisterPropertyChangedCallback(Pivot.SelectedIndexProperty, (_, _) =>
            {
                if (!state.Synchronizing) SyncSelection(pivot, state);
            });
            pivot.SelectionChanged += PivotSelectionChanged;
            state.ItemsChanged = (_, _) => SyncItems(pivot, state);
            pivot.Items.VectorChanged += state.ItemsChanged;
            if (state.External)
            {
                HideExternalHeader(pivot, state);
                return;
            }

            state.Host = host;
            state.NativeHeader = header;
            Grid.SetRow(navigation, Grid.GetRow(header));
            Grid.SetColumn(navigation, Grid.GetColumn(header));
            Grid.SetRowSpan(navigation, Grid.GetRowSpan(header));
            Grid.SetColumnSpan(navigation, Grid.GetColumnSpan(header));
            header.SizeChanged += HeaderSizeChanged;
            header.Opacity = 0;
            header.IsHitTestVisible = false;
            header.IsTabStop = false;
            AutomationProperties.SetAccessibilityView(header, Windows.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
            host.Children.Add(navigation);
        }

        private static void HideExternalHeader(Pivot pivot, HeaderState state)
        {
            var header = FindNativeHeader(pivot);
            if (header != null && VisualTreeHelper.GetParent(header) is Grid host)
            {
                if (state.LayoutHandler != null)
                {
                    pivot.LayoutUpdated -= state.LayoutHandler;
                    state.LayoutHandler = null;
                }
                if (state.Host != host)
                {
                    state.Host = host;
                    state.NativeHeader = header;
                    state.HeaderUnloaded = (_, _) =>
                    {
                        host.Unloaded -= state.HeaderUnloaded;
                        RestoreExternalHeader(state);
                        state.Host = null;
                        state.NativeHeader = null;
                        _ = pivot.Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () =>
                        {
                            if (pivot.IsLoaded && States.TryGetValue(pivot, out var current) && current == state) HideExternalHeader(pivot, state);
                        });
                    };
                    host.Unloaded += state.HeaderUnloaded;
                    // PivotLayoutElement also contains the ItemsPresenter in row 1.
                    // Keep that content visible and suppress only the header row.
                    var row = Grid.GetRow(header);
                    if (host.RowDefinitions.Count > row)
                    {
                        state.HeaderRow = host.RowDefinitions[row];
                        state.HeaderRowHeight = state.HeaderRow.Height;
                        state.HeaderRow.Height = new GridLength(0);
                    }
                    foreach (var child in host.Children.OfType<FrameworkElement>().Where(child => Grid.GetRow(child) == row))
                    {
                        state.HiddenHeaderElements[child] = (child.ReadLocalValue(UIElement.OpacityProperty), child.ReadLocalValue(UIElement.IsHitTestVisibleProperty));
                        child.Opacity = 0;
                        child.IsHitTestVisible = false;
                    }
                }
                return;
            }
            if (state.LayoutHandler != null) return;
            state.LayoutHandler = (_, _) => HideExternalHeader(pivot, state);
            pivot.LayoutUpdated += state.LayoutHandler;
        }

        private static void RestoreExternalHeader(HeaderState state)
        {
            if (state.HeaderRow != null) state.HeaderRow.Height = state.HeaderRowHeight;
            state.HeaderRow = null;
            foreach (var entry in state.HiddenHeaderElements)
            {
                var child = entry.Key;
                if (entry.Value.Opacity is double opacity) child.Opacity = opacity;
                else child.ClearValue(UIElement.OpacityProperty);
                if (entry.Value.HitTest is bool hitTest) child.IsHitTestVisible = hitTest;
                else child.ClearValue(UIElement.IsHitTestVisibleProperty);
            }
            state.HiddenHeaderElements.Clear();
        }

        private static void HeaderSizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (sender is not ContentControl header || VisualTreeHelper.GetParent(header) is not Grid host) return;
            var navigation = host.Children.OfType<NavigationView>().LastOrDefault();
            if (navigation != null && e.NewSize.Height > 0) navigation.Height = e.NewSize.Height;
        }

        private static void NavigationItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
        {
            if (sender.Tag is not Pivot pivot || !States.TryGetValue(pivot, out var state) || state.Synchronizing ||
                args.InvokedItemContainer is not NavigationViewItem item) return;
            var index = pivot.Items.IndexOf(item.Tag);
            if (index < 0 || pivot.SelectedIndex == index) return;
            state.Synchronizing = true;
            try { pivot.SelectedIndex = index; }
            finally { state.Synchronizing = false; }
        }

        private static object SelectedSource(Pivot pivot)
            => pivot.SelectedIndex >= 0 && pivot.SelectedIndex < pivot.Items.Count ? pivot.Items[pivot.SelectedIndex] : null;

        private static void PivotSelectionChanged(object sender, SelectionChangedEventArgs args)
        {
            var pivot = (Pivot)sender;
            if (!States.TryGetValue(pivot, out var state)) return;
            if (!state.Synchronizing) SyncSelection(pivot, state);
            if (state.SelectionRefreshQueued) return;
            state.SelectionRefreshQueued = true;
            _ = pivot.Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () =>
            {
                state.SelectionRefreshQueued = false;
                if (States.TryGetValue(pivot, out var active) && active == state && !state.Synchronizing)
                    SyncSelection(pivot, state);
            });
        }

        private static void SyncSelection(Pivot pivot, HeaderState state)
        {
            var source = SelectedSource(pivot);
            var selected = state.Navigation.MenuItems.OfType<NavigationViewItem>().FirstOrDefault(item => Equals(item.Tag, source));
            if (state.Navigation.MenuItems.Count != pivot.Items.Count || selected == null && source != null)
            {
                SyncItems(pivot, state);
                return;
            }
            if (ReferenceEquals(state.Navigation.SelectedItem, selected)) return;
            state.Synchronizing = true;
            try { state.Navigation.SelectedItem = selected; }
            finally { state.Synchronizing = false; }
        }

        private static void SyncItems(Pivot pivot, HeaderState state)
        {
            state.Synchronizing = true;
            try
            {
                var sources = pivot.Items.Cast<object>().ToList();
                // Keep the three primary detail tabs in the visible part of the
                // compact top navigation even when a playlist adds a fourth tab.
                if (state.Navigation.Name == "detailNavigation")
                {
                    var playlist = sources.OfType<PivotItem>().FirstOrDefault(item => item.Header is TextBlock text && text.Text == "播放列表");
                    if (playlist != null)
                    {
                        sources.Remove(playlist);
                        sources.Add(playlist);
                    }
                }
                var menu = state.Navigation.MenuItems;
                for (var index = 0; index < sources.Count; index++)
                {
                    var source = sources[index];
                    if (index < menu.Count && menu[index] is NavigationViewItem current && Equals(current.Tag, source)) continue;
                    var existing = menu.Skip(index).OfType<NavigationViewItem>().FirstOrDefault(item => Equals(item.Tag, source));
                    if (existing != null) menu.Remove(existing);
                    menu.Insert(index, existing ?? CreateItem(pivot, state.Navigation, source));
                }
                while (menu.Count > sources.Count) menu.RemoveAt(menu.Count - 1);
                state.Navigation.SelectedItem = menu.OfType<NavigationViewItem>().FirstOrDefault(item => Equals(item.Tag, SelectedSource(pivot)));
            }
            finally { state.Synchronizing = false; }
        }

        private static NavigationViewItem CreateItem(Pivot pivot, NavigationView navigation, object source)
        {
            var item = new NavigationViewItem { Tag = source, UseSystemFocusVisuals = false };
            if (navigation.Name == "detailNavigation") item.Padding = new Thickness(4, 0, 4, 0);
            var header = source is PivotItem pivotItem ? pivotItem.Header : source;
            if (header is TextBlock text)
            {
                if (text.Inlines.Count > 1 && text.Inlines.All(inline => inline is Run))
                {
                    var content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                    foreach (Run run in text.Inlines)
                    {
                        var part = new TextBlock { FontSize = run.FontSize, VerticalAlignment = VerticalAlignment.Center };
                        part.SetBinding(TextBlock.TextProperty, new Binding { Source = run, Path = new PropertyPath(nameof(Run.Text)), Mode = BindingMode.OneWay });
                        if (run.ReadLocalValue(TextElement.ForegroundProperty) != DependencyProperty.UnsetValue)
                            part.SetBinding(TextBlock.ForegroundProperty, new Binding { Source = run, Path = new PropertyPath(nameof(Run.Foreground)), Mode = BindingMode.OneWay });
                        content.Children.Add(part);
                    }
                    item.Content = content;
                }
                else
                {
                    var copy = new TextBlock { FontSize = text.FontSize };
                    copy.SetBinding(TextBlock.TextProperty, new Binding { Source = text, Path = new PropertyPath(nameof(TextBlock.Text)), Mode = BindingMode.OneWay });
                    item.Content = copy;
                }
            }
            else
            {
                item.Content = header;
                item.ContentTemplate = pivot.HeaderTemplate;
            }
            return item;
        }

        private static ContentControl FindNativeHeader(DependencyObject node, bool root = true)
        {
            if (node == null || node is PivotItem || !root && node is Pivot) return null;
            if (node is ContentControl control && control.Name == "HeaderClipper") return control;
            for (var index = 0; index < VisualTreeHelper.GetChildrenCount(node); index++)
            {
                var result = FindNativeHeader(VisualTreeHelper.GetChild(node, index), false);
                if (result != null) return result;
            }
            return null;
        }

        private static void Detach(Pivot pivot)
        {
            if (!States.TryGetValue(pivot, out var state)) return;
            state.Navigation.ItemInvoked -= NavigationItemInvoked;
            state.Navigation.Tag = null;
            pivot.UnregisterPropertyChangedCallback(Pivot.SelectedIndexProperty, state.SelectionToken);
            pivot.SelectionChanged -= PivotSelectionChanged;
            pivot.Items.VectorChanged -= state.ItemsChanged;
            if (state.LayoutHandler != null) pivot.LayoutUpdated -= state.LayoutHandler;
            if (state.External)
            {
                if (state.Host != null)
                {
                    state.Host.Unloaded -= state.HeaderUnloaded;
                    RestoreExternalHeader(state);
                }
            }
            else if (state.NativeHeader != null)
            {
                state.NativeHeader.SizeChanged -= HeaderSizeChanged;
                state.NativeHeader.ClearValue(UIElement.OpacityProperty);
                state.NativeHeader.ClearValue(UIElement.IsHitTestVisibleProperty);
                state.NativeHeader.ClearValue(Control.IsTabStopProperty);
                state.NativeHeader.ClearValue(AutomationProperties.AccessibilityViewProperty);
                state.Host.Children.Remove(state.Navigation);
            }
            States.Remove(pivot);
        }
    }
}
