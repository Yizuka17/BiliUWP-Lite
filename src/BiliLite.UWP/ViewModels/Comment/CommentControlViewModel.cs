using BiliLite.Models.Common;
using BiliLite.Services;
using BiliLite.ViewModels.Common;
using PropertyChanged;
using System.Collections.ObjectModel;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace BiliLite.ViewModels.Comment
{
    public class CommentControlViewModel : BaseViewModel
    {
        public ObservableCollection<CommentViewModel> Comments { get; set; } =
            new ObservableCollection<CommentViewModel>();

        public bool Loading { get; set; }

        [DependsOn(nameof(Loading))] public bool PrLoadVisibility => Loading;

        public bool NoRepostVisibility { get; set; } = false;

        public bool CloseRepostVisibility { get; set; } = false;

        public bool BtnLoadMoreVisibility { get; set; }

        public CommentViewModel DetailRoot { get; set; }

        public string DetailReplyCount { get; set; }

        public bool HotCommentsVisibility { get; set; } = true;

        public bool NewCommentVisibility { get; set; } = true;

        public bool IsCommentDialog { private get; set; } = true;

        public double Width { get; set; } = 320;

        public bool IsNarrowMode { get; set; } = true;

        [DependsOn(nameof(IsNarrowMode))] public bool IsWideMode => !IsNarrowMode;

        [DependsOn(nameof(IsNarrowMode))] public int BodyColumn => IsNarrowMode ? 0 : 1;
        [DependsOn(nameof(IsNarrowMode))] public int BodyColumnSpan => IsNarrowMode ? 3 : 2;
        [DependsOn(nameof(IsNarrowMode))] public Thickness BodyMargin => IsNarrowMode ? new Thickness(8, 0, 0, 0) : new Thickness(0);

        public bool IsNarrow2Mode { get; set; }

        public void UpdateLayoutWidth(double width)
        {
            Width = width;
            IsNarrowMode = width < 360;
            IsNarrow2Mode = width < 200;
        }

        [DependsOn(nameof(IsNarrow2Mode))]
        public Orientation CommentActionOrientation => IsNarrow2Mode ? Orientation.Vertical : Orientation.Horizontal;

        [DependsOn(nameof(IsWideMode))]
        public Thickness ListViewCommentsPadding => IsWideMode ? new Thickness(0, 0, 12, 0) : new Thickness(0);

        [DoNotNotify]
        public static int CommentFontSize => SettingService.GetValue(SettingConstants.UI.COMMENT_FONT_SIZE, SettingConstants.UI.DEFAULT_COMMENT_FONT_SIZE);
    }
}
