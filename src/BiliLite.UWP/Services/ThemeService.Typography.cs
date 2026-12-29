using System;
using System.Collections.Generic;
using System.Diagnostics;
using Windows.System.Power;
using Windows.UI.Core;
using System.Runtime.CompilerServices;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Documents;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Media;
using BiliLite.Models.Common;
using CommunityToolkit.WinUI.Controls;

namespace BiliLite.Services
{
    public partial class ThemeService
    {
        private sealed class TypographyState
        {
            public bool Captured;
            public int Version;
            public object Family, Weight;
        }
        private readonly ConditionalWeakTable<DependencyObject, TypographyState> m_typography = new ConditionalWeakTable<DependencyObject, TypographyState>();
        private FrameworkElement m_typographyRoot;
        private Window m_typographyWindow;
        private int m_typographyVersion;
        private readonly Queue<DependencyObject> m_typographyPending = new Queue<DependencyObject>();
        private readonly ConditionalWeakTable<FlyoutBase, TypographyState> m_typographyFlyouts = new ConditionalWeakTable<FlyoutBase, TypographyState>();
        private readonly ConditionalWeakTable<FrameworkElement, TypographyBranchState> m_typographyBranches = new ConditionalWeakTable<FrameworkElement, TypographyBranchState>();

        private sealed class TypographyBranchState
        {
            public bool VisibilityObserved;
            public bool ExpansionObserved;
            public bool HostObserved;
            public bool LayoutPending;
            public int PreparedVersion;
        }
        private bool m_typographyWorkQueued;
        private bool m_hasTypographyOverrides;
        private long m_lastTypographyScan;
        private FontFamily m_appliedFamily;
        private string m_customFamily;
        private int m_customWeight;
        private FontFamily m_defaultTextFamily;

        private void InitializeTypography()
        {
            if (m_typographyRoot == null)
            {
                m_typographyWindow = Window.Current;
                m_typographyRoot = m_typographyWindow.Content as FrameworkElement;
                App.Current.Resources.TryGetValue("ContentControlThemeFontFamily", out var originalFamily);
                m_defaultTextFamily = originalFamily as FontFamily ?? new FontFamily("Segoe UI");
                if (m_typographyRoot == null) return;
                m_typographyRoot.LayoutUpdated += TypographyLayoutUpdated;
                SettingService.ValueChanged += TypographyPreferenceChanged;
                m_typographyWindow.Closed += (_, _) => SettingService.ValueChanged -= TypographyPreferenceChanged;
            }
            ApplyTypography();
        }
        private void TypographyPreferenceChanged(object sender, string key)
        {
            if (key != SettingConstants.UI.FONT_FAMILY && key != FontCatalog.UiWeightKey) return;
            if (m_typographyRoot.Dispatcher.HasThreadAccess) ApplyTypography();
            else _ = m_typographyRoot.Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, ApplyTypography);
        }
        public void ApplyTypography()
        {
            m_customFamily = SettingService.GetValue(SettingConstants.UI.FONT_FAMILY, "");
            m_customWeight = SettingService.GetValue(FontCatalog.UiWeightKey, 0);
            if (m_customWeight < 1 || m_customWeight > 999) m_customWeight = 0;
            var family = string.IsNullOrWhiteSpace(m_customFamily) ? m_defaultTextFamily : new FontFamily(m_customFamily);
            foreach (var key in new[] { "ContentControlThemeFontFamily", "ControlContentThemeFontFamily", "TextControlThemeFontFamily" }) App.Current.Resources[key] = family;
            m_appliedFamily = family;
            ApplyTypographyResources(family);
            m_hasTypographyOverrides |= !string.IsNullOrWhiteSpace(m_customFamily) || m_customWeight > 0;
            m_typographyVersion++;
            m_typographyPending.Clear();
            if (!m_hasTypographyOverrides || m_typographyRoot == null) return;
            // Set the inherited defaults and observe the root frame before App assigns its content.
            // Leave low-priority scans as a fallback, never the first pass after a font change.
            m_lastTypographyScan = Stopwatch.GetTimestamp();
            ApplyTypographySubtree(m_typographyRoot);
            PrepareOpenPopups();
        }

        private void PrepareOpenPopups()
        {
            foreach (var popup in VisualTreeHelper.GetOpenPopups(m_typographyWindow))
                PrepareTypographyBranch(popup.Child as FrameworkElement);
        }
        private void ApplyTypographyResources(FontFamily family)
        {
            var resources = App.Current.Resources;
            var customWeight = new FontWeight { Weight = (ushort)m_customWeight };
            resources["UiFontWeightNormal"] = m_customWeight > 0 ? customWeight : FontWeights.Normal;
            resources["UiFontWeightMedium"] = m_customWeight > 0 ? customWeight : FontWeights.Medium;
            resources["UiFontWeightSemiBold"] = m_customWeight > 0 ? customWeight : FontWeights.SemiBold;
            resources["UiFontWeightBold"] = m_customWeight > 0 ? customWeight : FontWeights.Bold;

            // Implicit styles give newly realized text the chosen defaults on its first layout.
            void SetDefaults(Type type, DependencyProperty familyProperty, DependencyProperty weightProperty)
            {
                var style = new Style(type);
                if (!string.IsNullOrWhiteSpace(m_customFamily))
                    style.Setters.Add(new Setter(familyProperty, family));
                if (m_customWeight > 0)
                    style.Setters.Add(new Setter(weightProperty, customWeight));
                resources[type] = style;
            }
            SetDefaults(typeof(TextBlock), TextBlock.FontFamilyProperty, TextBlock.FontWeightProperty);
            SetDefaults(typeof(RichTextBlock), RichTextBlock.FontFamilyProperty, RichTextBlock.FontWeightProperty);
            // These presenters can be realized outside the page's visual tree.
            foreach (var type in new[] { typeof(ToolTip), typeof(FlyoutPresenter), typeof(MenuFlyoutPresenter), typeof(PivotHeaderItem) })
                SetDefaults(type, Control.FontFamilyProperty, Control.FontWeightProperty);
        }

        private void TypographyLayoutUpdated(object sender, object e)
        {
            if (!m_hasTypographyOverrides || m_typographyWorkQueued || m_typographyPending.Count != 0) return;
            var elapsed = (Stopwatch.GetTimestamp() - m_lastTypographyScan) / (double)Stopwatch.Frequency;
            if (elapsed < 1 || elapsed < 2 && PowerManager.PowerSupplyStatus == PowerSupplyStatus.NotPresent) return;
            QueueTypographyScan();
        }

        private void QueueTypographyScan()
        {
            if (!m_hasTypographyOverrides || m_typographyRoot == null) return;
            m_lastTypographyScan = Stopwatch.GetTimestamp();
            m_typographyPending.Enqueue(m_typographyRoot);
            foreach (var popup in VisualTreeHelper.GetOpenPopups(m_typographyWindow))
                if (popup.Child != null) m_typographyPending.Enqueue(popup.Child);
            QueueTypographyWork();
        }

        private void QueueTypographyWork()
        {
            if (m_typographyWorkQueued || m_typographyPending.Count == 0) return;
            m_typographyWorkQueued = true;
            _ = m_typographyRoot.Dispatcher.RunAsync(CoreDispatcherPriority.Low, ProcessTypographyWork);
        }

        private void ProcessTypographyWork()
        {
            m_typographyWorkQueued = false;
            // Keep each dispatch short so scrolling and input can run between slices.
            var budget = Stopwatch.StartNew();
            while (m_typographyPending.Count > 0 && budget.ElapsedMilliseconds < 3)
            {
                var node = m_typographyPending.Dequeue();
                ApplyTypographyElement(node, m_typographyPending);
            }
            QueueTypographyWork();
        }

        // Apply font settings only to the content being revealed or realized.
        public void ApplyTypographySubtree(DependencyObject root)
        {
            if (!m_hasTypographyOverrides || root == null) return;
            var pending = new Queue<DependencyObject>();
            pending.Enqueue(root);
            while (pending.Count > 0)
                ApplyTypographyElement(pending.Dequeue(), pending);
        }

        public void PrepareTypographyBranch(FrameworkElement root)
        {
            if (!m_hasTypographyOverrides || root == null) return;
            ApplyTypographySubtree(root);
            PrepareTypographyAfterLayout(root);
        }

        // Pivot reloads neighboring items during a live swipe. Existing text keeps
        // its font, and container/content observers handle newly realized children.
        public void PrepareTypographyOnLoad(FrameworkElement root)
        {
            if (!m_hasTypographyOverrides || root == null) return;
            var state = m_typographyBranches.GetValue(root, _ => new TypographyBranchState());
            if (state.PreparedVersion == m_typographyVersion) return;
            state.PreparedVersion = m_typographyVersion;
            PrepareTypographyBranch(root);
        }

        private void PrepareTypographyAfterLayout(FrameworkElement root)
        {
            // Some templates create their children during the next measure pass.
            // Check this branch once after layout, before relying on the periodic fallback.
            var state = m_typographyBranches.GetValue(root, _ => new TypographyBranchState());
            if (state.LayoutPending) return;
            state.LayoutPending = true;
            EventHandler<object> onLayout = null;
            onLayout = (_, _) =>
            {
                root.LayoutUpdated -= onLayout;
                state.LayoutPending = false;
                ApplyTypographySubtree(root);
            };
            root.LayoutUpdated += onLayout;
        }

        private void ObserveTypographyHost(FrameworkElement host)
        {
            var state = m_typographyBranches.GetValue(host, _ => new TypographyBranchState());
            if (state.HostObserved) return;
            state.HostObserved = true;
            switch (host)
            {
                case ContentControl _:
                    host.RegisterPropertyChangedCallback(ContentControl.ContentProperty, (sender, _) =>
                    {
                        var content = ((ContentControl)sender).Content as FrameworkElement;
                        if (content != null) PrepareTypographyBranch(content);
                        else PrepareTypographyAfterLayout((FrameworkElement)sender);
                    });
                    break;
                case Pivot pivot:
                    pivot.PivotItemLoading += (_, args) => PrepareTypographyOnLoad(args.Item);
                    break;
                case ListViewBase list:
                    list.ContainerContentChanging += TypographyContainerChanging;
                    break;
                case ComboBox combo:
                    combo.DropDownOpened += (_, _) => PrepareOpenPopups();
                    break;
                case ItemsControl items:
                    // Data templates are created in measure. Coalesce a whole batch of additions.
                    items.Items.VectorChanged += (_, _) => PrepareTypographyAfterLayout(items);
                    break;
                case Microsoft.UI.Xaml.Controls.ItemsRepeater repeater:
                    repeater.ElementPrepared += (_, args) => PrepareTypographyBranch(args.Element as FrameworkElement);
                    break;
                case Microsoft.UI.Xaml.Controls.TabView tabs:
                    tabs.SelectionChanged += (_, _) =>
                    {
                        if (tabs.SelectedItem is Microsoft.UI.Xaml.Controls.TabViewItem tab)
                            PrepareTypographyBranch(tab.Content as FrameworkElement);
                    };
                    break;
            }
        }

        private void ObserveCollapsedBranch(FrameworkElement element)
        {
            var state = m_typographyBranches.GetValue(element, _ => new TypographyBranchState());
            if (state.VisibilityObserved) return;
            state.VisibilityObserved = true;
            element.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (sender, _) =>
            {
                if (sender is FrameworkElement branch && branch.Visibility == Visibility.Visible)
                    PrepareTypographyBranch(branch);
            });
        }

        private void ObserveSettingsExpander(SettingsExpander expander)
        {
            var state = m_typographyBranches.GetValue(expander, _ => new TypographyBranchState());
            if (state.ExpansionObserved) return;
            state.ExpansionObserved = true;
            expander.RegisterPropertyChangedCallback(SettingsExpander.IsExpandedProperty, (sender, _) =>
            {
                if (sender is SettingsExpander branch && branch.IsExpanded)
                    PrepareTypographyBranch(branch);
            });
        }

        private void ObserveFlyout(FlyoutBase flyout)
        {
            if (flyout == null || m_typographyFlyouts.TryGetValue(flyout, out _)) return;
            m_typographyFlyouts.Add(flyout, new TypographyState());
            flyout.Opened += (_, _) => PrepareOpenPopups();
            flyout.Opening += (sender, _) =>
            {
                if (sender is Flyout content) PrepareTypographyBranch(content.Content as FrameworkElement);
                if (sender is MenuFlyout menu)
                {
                    foreach (var item in menu.Items) PrepareTypographyBranch(item);
                }
            };
        }

        private void TypographyContainerChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
        {
            if (args.InRecycleQueue || !m_hasTypographyOverrides || args.ItemContainer == null) return;
            PrepareTypographyBranch(args.ItemContainer);
        }

        private static bool IsIconFamily(string family) => !string.IsNullOrEmpty(family) &&
            (family.IndexOf("icon", StringComparison.OrdinalIgnoreCase) >= 0 || family.IndexOf("MDL2", StringComparison.OrdinalIgnoreCase) >= 0 ||
             family.IndexOf("Font Awesome", StringComparison.OrdinalIgnoreCase) >= 0 || family.IndexOf("vanfont", StringComparison.OrdinalIgnoreCase) >= 0 ||
             family.IndexOf("FansNum", StringComparison.OrdinalIgnoreCase) >= 0);
        private void ApplyTypographyElement(DependencyObject node, Queue<DependencyObject> pending)
        {
            if (node == null || node is IconElement || node.GetType().Namespace == "FontAwesome5" ||
                node.GetType().Namespace?.StartsWith("NSDanmaku", StringComparison.Ordinal) == true) return;
            if (node is FrameworkElement element && element.Visibility == Visibility.Collapsed)
            {
                ObserveCollapsedBranch(element);
                return;
            }
            if (node is FrameworkElement owner)
            {
                ObserveFlyout(owner.ContextFlyout);
                ObserveFlyout(FlyoutBase.GetAttachedFlyout(owner));
            }
            if (node is Button button) ObserveFlyout(button.Flyout);
            if (node is SettingsExpander expander) ObserveSettingsExpander(expander);
            if (node is Frame || node.GetType() == typeof(ContentControl) || node is ItemsControl ||
                node is Microsoft.UI.Xaml.Controls.ItemsRepeater || node is Microsoft.UI.Xaml.Controls.TabView)
                ObserveTypographyHost((FrameworkElement)node);
            if (node is TextBlock) ApplyTypographyNode(node, TextBlock.FontFamilyProperty, TextBlock.FontWeightProperty);
            else if (node is RichTextBlock) ApplyTypographyNode(node, RichTextBlock.FontFamilyProperty, RichTextBlock.FontWeightProperty);
            else if (node is ContentPresenter) ApplyTypographyNode(node, ContentPresenter.FontFamilyProperty, ContentPresenter.FontWeightProperty);
            else if (node is Control) ApplyTypographyNode(node, Control.FontFamilyProperty, Control.FontWeightProperty);
            if (node is TextBlock text) foreach (var inline in text.Inlines) ApplyInline(inline);
            if (node is RichTextBlock rich) foreach (var block in rich.Blocks) if (block is Paragraph paragraph) foreach (var inline in paragraph.Inlines) ApplyInline(inline);
            var count = VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < count; i++) pending.Enqueue(VisualTreeHelper.GetChild(node, i));
        }
        private void ApplyInline(Inline inline)
        {
            ApplyTypographyNode(inline, TextElement.FontFamilyProperty, TextElement.FontWeightProperty);
            if (inline is Span span) foreach (var child in span.Inlines) ApplyInline(child);
        }
        private void ApplyTypographyNode(DependencyObject node, DependencyProperty fontProperty, DependencyProperty weightProperty)
        {
            var state = m_typography.GetValue(node, _ => new TypographyState());
            var current = node.GetValue(fontProperty) as FontFamily;
            if (IsIconFamily(current?.Source)) return;
            if (state.Captured && state.Version == m_typographyVersion &&
                (string.IsNullOrWhiteSpace(m_customFamily) || current?.Source == m_customFamily) &&
                (m_customWeight == 0 || ((FontWeight)node.GetValue(weightProperty)).Weight == m_customWeight)) return;
            if (!state.Captured) { state.Family = node.ReadLocalValue(fontProperty); state.Weight = node.ReadLocalValue(weightProperty); state.Captured = true; }
            if (!string.IsNullOrWhiteSpace(m_customFamily))
            {
                if (current?.Source != m_customFamily) node.SetValue(fontProperty, m_appliedFamily);
            }
            else if (state.Version != m_typographyVersion)
            {
                if (state.Family is FontFamily original) node.SetValue(fontProperty, original); else node.ClearValue(fontProperty);
            }
            if (m_customWeight > 0)
            {
                if (((FontWeight)node.GetValue(weightProperty)).Weight != m_customWeight) node.SetValue(weightProperty, new FontWeight { Weight = (ushort)m_customWeight });
            }
            else if (state.Version != m_typographyVersion)
            {
                if (state.Weight is FontWeight weight) node.SetValue(weightProperty, weight); else node.ClearValue(weightProperty);
            }
            state.Version = m_typographyVersion;
        }
    }
}
