using System;

namespace WindEngine.Platforms.Android
{
    public static class EntryModule
    {
        internal static void LogException(string area, Exception exception)
        {
            AndroidLog.Error("WindEngine", $"{area}: {exception.Message}");
            if (exception.StackTrace != null)
            {
                AndroidLog.Error("WindEngine", exception.StackTrace);
            }

            if (exception.InnerException != null)
            {
                AndroidLog.Error("WindEngine", $"{area} inner: {exception.InnerException.Message}");
                if (exception.InnerException.StackTrace != null)
                {
                    AndroidLog.Error("WindEngine", exception.InnerException.StackTrace);
                }
            }
        }
    }
}
