using Windows.System.Power;

namespace BiliLite.Services
{
    internal static class DanmakuPowerMode
    {
        public static bool IsSavingPower =>
            PowerManager.PowerSupplyStatus == PowerSupplyStatus.NotPresent ||
            PowerManager.EnergySaverStatus == EnergySaverStatus.On;

        public static int FrameRate => IsSavingPower ? 30 : 60;

        // 高 DPI 屏幕全屏时限制弹幕层的像素数，保持逻辑字号和运动距离。
        public static float MaximumScale(bool fullscreen) => fullscreen && IsSavingPower ? 1.25f : float.PositiveInfinity;
    }
}
