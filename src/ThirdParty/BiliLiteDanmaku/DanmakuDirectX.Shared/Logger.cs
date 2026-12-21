// 本仓库独立实现，不涉及 Richasy/danmaku-kernel 的代码。
using System;
using System.Diagnostics;

namespace DanmakuDirectX
{
    /// <summary>
    /// 引擎诊断开关。
    ///
    /// 宿主（App）只要挂上 <see cref="LogSink"/>，引擎的生命周期/失败原因就会进宿主的日志管道；
    /// 不挂的话 Release 构建里什么都不会输出（Debug 构建还会额外写 <see cref="Debug"/>）。
    /// </summary>
    public static class DanmakuDiagnostics
    {
        /// <summary>
        /// 是否把日志写到 <see cref="Debug"/>（Debug 构建默认开启）。
        /// </summary>
        public static bool EnableDebugOutput { get; set; }
#if DEBUG
            = true;
#else
            = false;
#endif

        /// <summary>
        /// 是否输出逐条弹幕级别的日志（排版失败、被密度控制丢弃等）。默认关闭，排查时再开。
        /// </summary>
        public static bool EnableVerbose { get; set; }

        /// <summary>
        /// 宿主日志回调，可为 null。任意线程都可能调用，实现方需要保证线程安全。
        /// </summary>
        public static Action<string> LogSink { get; set; }
    }

    /// <summary>
    /// 引擎内部日志。Release 构建也会走 <see cref="DanmakuDiagnostics.LogSink"/>，
    /// 这样宿主日志里能看到引擎到底卡在哪一步。
    /// </summary>
    internal static class Logger
    {
        private const string Prefix = "[DanmakuDirectX] ";

        public static void Log(string message)
        {
            Write(message, false);
        }

        public static void LogVerbose(string message)
        {
            if (DanmakuDiagnostics.EnableVerbose)
            {
                Write(message, false);
            }
        }

        public static void LogError(string message)
        {
            Write(message, true);
        }

        public static void LogError(string message, Exception exception)
        {
            Write(message + " | " + Describe(exception), true);
        }

        /// <summary>
        /// 把异常整理成一行可搜索的文本（含 HResult，D3D/D2D 的 HRESULT 一眼能看出原因）。
        /// </summary>
        public static string Describe(Exception exception)
        {
            if (exception == null)
            {
                return "(null)";
            }

            var text = exception.GetType().Name + ": " + exception.Message
                + " (HRESULT=0x" + exception.HResult.ToString("X8") + ")";

            var inner = exception.InnerException;
            if (inner != null)
            {
                text += " <- " + inner.GetType().Name + ": " + inner.Message;
            }

            return text;
        }

        private static void Write(string message, bool isError)
        {
            var text = Prefix + (isError ? "[ERROR] " : string.Empty) + (message ?? string.Empty);

            if (DanmakuDiagnostics.EnableDebugOutput)
            {
                Debug.WriteLine(text);
            }

            var sink = DanmakuDiagnostics.LogSink;
            if (sink != null)
            {
                try
                {
                    sink(text);
                }
                catch
                {
                    // 日志回调自身异常不能影响渲染。
                }
            }
        }
    }
}
