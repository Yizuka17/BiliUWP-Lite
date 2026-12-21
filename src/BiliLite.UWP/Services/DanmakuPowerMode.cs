using Windows.System.Power;

namespace BiliLite.Services
{
    internal static class DanmakuPowerMode
    {
        public static bool IsSavingPower =>
            PowerManager.PowerSupplyStatus == PowerSupplyStatus.NotPresent ||
            PowerManager.EnergySaverStatus == EnergySaverStatus.On;

        public static int FrameRate => IsSavingPower ? 30 : 60;
    }
}
