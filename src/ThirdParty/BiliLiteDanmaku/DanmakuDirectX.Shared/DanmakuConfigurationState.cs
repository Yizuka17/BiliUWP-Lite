// 派生自 Richasy/danmaku-kernel（MIT，Copyright (c) Richasy）：
//   src/Danmaku.Core/DanmakuConfigurationState.cs —— 结构与算法沿用上游，命名与线程模型按本仓库调整。
using System;
using Windows.UI;

namespace DanmakuDirectX
{
    /// <summary>
    /// 配置的运行时状态（全部为具体值，渲染线程高频读取，故不提供可空语义）。
    /// </summary>
    internal sealed class DanmakuConfigurationState
    {
        private volatile bool _autoControlDensity = true;
        private volatile bool _isTextBold;
        private volatile bool _noOverlapSubtitle;
        private volatile bool _enableParallelUpdate;
        private volatile int _rollingDensity = -1;
        private volatile float _fontSizeScale = 1f;
        private volatile float _rollingAreaRatio = 0.8f;
        private volatile float _rollingSpeed = 0.1f;
        private volatile float _textOpacity = 1f;
        private volatile float _outlineSize = 2f;
        private Color _borderColor = Color.FromArgb(255, 0, 0, 255);
        private volatile string _fontFamilyName = DanmakuConfiguration.DefaultFontFamilyName;

        public bool AutoControlDensity
        {
            get { return _autoControlDensity; }
            set { _autoControlDensity = value; }
        }

        public bool IsTextBold
        {
            get { return _isTextBold; }
            set { _isTextBold = value; }
        }

        public bool NoOverlapSubtitle
        {
            get { return _noOverlapSubtitle; }
            set { _noOverlapSubtitle = value; }
        }

        public bool EnableParallelUpdate
        {
            get { return _enableParallelUpdate; }
            set { _enableParallelUpdate = value; }
        }

        public int RollingDensity
        {
            get { return _rollingDensity; }
            set { _rollingDensity = value; }
        }

        public float FontSizeScale
        {
            get { return _fontSizeScale; }
            set { _fontSizeScale = value > 0 ? value : 1f; }
        }

        public float RollingAreaRatio
        {
            get { return _rollingAreaRatio; }
            set
            {
                if (value > 0f && value <= 1f)
                {
                    _rollingAreaRatio = value;
                }
            }
        }

        /// <summary>滚动速度，单位：物理像素 / 毫秒。</summary>
        public float RollingSpeed
        {
            get { return _rollingSpeed; }
            set { _rollingSpeed = value; }
        }

        public float TextOpacity
        {
            get { return _textOpacity; }
            set
            {
                if (value >= 0f && value <= 1f)
                {
                    _textOpacity = value;
                }
            }
        }

        public float OutlineSize
        {
            get { return _outlineSize; }
            set
            {
                if (value >= 0f)
                {
                    _outlineSize = value;
                }
            }
        }

        public Color BorderColor
        {
            get { return _borderColor; }
            set { _borderColor = value; }
        }

        public string FontFamilyName
        {
            get { return _fontFamilyName; }
            set
            {
                _fontFamilyName = string.IsNullOrEmpty(value) ? DanmakuConfiguration.DefaultFontFamilyName : value;
            }
        }

        /// <summary>
        /// 由配置对象创建状态。
        /// </summary>
        public static DanmakuConfigurationState FromConfiguration(DanmakuConfiguration config, float scale)
        {
            var state = new DanmakuConfigurationState();
            state.ApplyConfiguration(config ?? DanmakuConfiguration.CreateDefault(), scale, null);
            return state;
        }

        /// <summary>
        /// 应用配置更新（只更新非空项）。
        /// </summary>
        /// <param name="config">新配置。</param>
        /// <param name="scale">DPI 缩放，用于把速度档位换算成像素/毫秒。</param>
        /// <param name="onRollingAreaRatioChanged">滚动区域比例变化回调。</param>
        public void ApplyConfiguration(DanmakuConfiguration config, float scale, Action<float> onRollingAreaRatioChanged)
        {
            if (config == null)
            {
                return;
            }

            if (config.AutoControlDensity.HasValue)
            {
                AutoControlDensity = config.AutoControlDensity.Value;
            }

            if (config.IsTextBold.HasValue)
            {
                IsTextBold = config.IsTextBold.Value;
            }

            if (config.NoOverlapSubtitle.HasValue)
            {
                NoOverlapSubtitle = config.NoOverlapSubtitle.Value;
            }

            if (config.EnableParallelUpdate.HasValue)
            {
                EnableParallelUpdate = config.EnableParallelUpdate.Value;
            }

            if (config.RollingDensity.HasValue)
            {
                RollingDensity = config.RollingDensity.Value;
            }

            if (config.FontSizeScale.HasValue)
            {
                FontSizeScale = (float)config.FontSizeScale.Value;
            }

            if (config.RollingAreaRatio.HasValue)
            {
                RollingAreaRatio = config.RollingAreaRatio.Value;
                if (onRollingAreaRatioChanged != null)
                {
                    onRollingAreaRatioChanged(RollingAreaRatio);
                }
            }

            if (config.RollingSpeedBase.HasValue)
            {
                RollingSpeed = (float)(config.RollingSpeedBase.Value * 0.02 * scale);
            }

            if (config.TextOpacity.HasValue)
            {
                TextOpacity = (float)config.TextOpacity.Value;
            }

            if (config.OutlineSize.HasValue)
            {
                OutlineSize = (float)config.OutlineSize.Value;
            }

            if (config.BorderColor.HasValue)
            {
                BorderColor = config.BorderColor.Value;
            }

            if (!string.IsNullOrEmpty(config.FontFamilyName))
            {
                FontFamilyName = config.FontFamilyName;
            }
        }

    }
}
