using System;
using System.Threading.Tasks;
using System.Windows.Input;
using BiliLite.Extensions.Notifications;
using BiliLite.Services;
using Microsoft.UI.Xaml.Controls;
using Windows.UI.Core;
using Windows.UI.Xaml;

namespace BiliLite.Controls
{
    // Adapt existing list refresh commands without changing their filters or pagination rules.
    public static class PullToRefresh
    {
        private sealed class RequestState
        {
            public bool Running;
            public TaskCompletionSource<bool> Completion;
        }

        private static readonly DependencyProperty StateProperty = DependencyProperty.RegisterAttached(
            "State", typeof(object), typeof(PullToRefresh), new PropertyMetadata(null));
        public static readonly DependencyProperty CommandProperty = DependencyProperty.RegisterAttached(
            "Command", typeof(ICommand), typeof(PullToRefresh), new PropertyMetadata(null, CommandChanged));
        public static readonly DependencyProperty IsBusyProperty = DependencyProperty.RegisterAttached(
            "IsBusy", typeof(bool), typeof(PullToRefresh), new PropertyMetadata(false, BusyChanged));
        public static ICommand GetCommand(DependencyObject target) => (ICommand)target.GetValue(CommandProperty);
        public static void SetCommand(DependencyObject target, ICommand value) => target.SetValue(CommandProperty, value);
        public static bool GetIsBusy(DependencyObject target) => (bool)target.GetValue(IsBusyProperty);
        public static void SetIsBusy(DependencyObject target, bool value) => target.SetValue(IsBusyProperty, value);

        private static RequestState GetState(RefreshContainer target)
        {
            if (target.GetValue(StateProperty) is RequestState existing) return existing;
            var state = new RequestState();
            target.SetValue(StateProperty, state);
            target.Unloaded += (_, __) => state.Completion?.TrySetResult(true);
            return state;
        }

        private static void CommandChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
        {
            if (target is not RefreshContainer container) return;
            container.RefreshRequested -= Requested;
            if (args.NewValue != null) container.RefreshRequested += Requested;
        }

        private static void BusyChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
        {
            if (target is RefreshContainer container && !(bool)args.NewValue)
                GetState(container).Completion?.TrySetResult(true);
        }

        private static async void Requested(RefreshContainer sender, RefreshRequestedEventArgs args)
        {
            await RunAsync(sender, args, async () => {
                var command = GetCommand(sender);
                if (GetIsBusy(sender) || command?.CanExecute(null) != true) return;
                var state = GetState(sender);
                state.Completion = new TaskCompletionSource<bool>();
                try
                {
                    command.Execute(null);
                    // Allow OneWay bindings to apply the view model's synchronous Loading change.
                    await sender.Dispatcher.RunAsync(CoreDispatcherPriority.Low, () => { });
                    if (GetIsBusy(sender)) await state.Completion.Task;
                }
                finally { state.Completion = null; }
            });
        }

        public static async Task RunAsync(RefreshContainer sender, RefreshRequestedEventArgs args, Func<Task> refresh)
        {
            using (args.GetDeferral())
            {
                var state = GetState(sender);
                if (state.Running) return;
                state.Running = true;
                try { await refresh(); }
                catch (Exception ex)
                {
                    GlobalLogger.FromCurrentType().Warn("下拉刷新失败", ex);
                    NotificationShowExtensions.ShowMessageToast("刷新失败，请重试");
                }
                finally { state.Running = false; }
            }
        }
    }
}
