using System;

namespace KioskHardware.Abstractions
{
    public enum HardwareLogLevel
    {
        Trace = 0,
        Debug = 1,
        Information = 2,
        Warning = 3,
        Error = 4
    }

    public interface IHardwareLogger
    {
        void Log(HardwareLogLevel level, string category, string message, Exception? exception = null);
    }

    public sealed class NullHardwareLogger : IHardwareLogger
    {
        public static NullHardwareLogger Instance { get; } = new NullHardwareLogger();

        private NullHardwareLogger()
        {
        }

        public void Log(HardwareLogLevel level, string category, string message, Exception? exception = null)
        {
        }
    }

    public static class HardwareLoggerExtensions
    {
        public static void LogTrace(this IHardwareLogger logger, string category, string message, Exception? exception = null)
            => logger.Log(HardwareLogLevel.Trace, category, message, exception);

        public static void LogDebug(this IHardwareLogger logger, string category, string message, Exception? exception = null)
            => logger.Log(HardwareLogLevel.Debug, category, message, exception);

        public static void LogInformation(this IHardwareLogger logger, string category, string message, Exception? exception = null)
            => logger.Log(HardwareLogLevel.Information, category, message, exception);

        public static void LogWarning(this IHardwareLogger logger, string category, string message, Exception? exception = null)
            => logger.Log(HardwareLogLevel.Warning, category, message, exception);

        public static void LogError(this IHardwareLogger logger, string category, string message, Exception? exception = null)
            => logger.Log(HardwareLogLevel.Error, category, message, exception);
    }
}
