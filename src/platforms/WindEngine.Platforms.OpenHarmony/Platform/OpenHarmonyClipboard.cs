using System;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.OpenHarmony
{
    internal static unsafe class OpenHarmonyClipboard
    {
        private const int Success = 0;
        public static string GetText()
        {
            OH_Pasteboard* pasteboard = OHPasteboard.OH_Pasteboard_Create();
            if (pasteboard == null)
            {
                return string.Empty;
            }

            OH_UdmfData* data = null;
            try
            {
                int status = Success;
                data = OHPasteboard.OH_Pasteboard_GetData(pasteboard, &status);
                if (status != Success || data == null)
                {
                    Hilog.Warn("WindEngine", $"Failed to read OpenHarmony pasteboard: {status}");
                    return string.Empty;
                }

                uint recordCount = 0;
                OH_UdmfRecord** records = OHUdmf.OH_UdmfData_GetRecords(data, &recordCount);
                if (records == null)
                {
                    return string.Empty;
                }

                for (uint index = 0; index < recordCount; index++)
                {
                    OH_UdmfRecord* record = records[index];
                    if (record == null)
                    {
                        continue;
                    }

                    OH_UdsPlainText* plainText = OHUdmf.OH_UdsPlainText_Create();
                    if (plainText == null)
                    {
                        continue;
                    }

                    try
                    {
                        if (OHUdmf.OH_UdmfRecord_GetPlainText(record, plainText) != Success)
                        {
                            continue;
                        }

                        sbyte* content = OHUdmf.OH_UdsPlainText_GetContent(plainText);
                        if (content != null)
                        {
                            return Marshal.PtrToStringUTF8((IntPtr)content) ?? string.Empty;
                        }
                    }
                    finally
                    {
                        OHUdmf.OH_UdsPlainText_Destroy(plainText);
                    }
                }

                return string.Empty;
            }
            catch (Exception ex)
            {
                Hilog.Error("WindEngine", $"Failed to read OpenHarmony pasteboard: {ex}");
                return string.Empty;
            }
            finally
            {
                if (data != null)
                {
                    OHUdmf.OH_UdmfData_Destroy(data);
                }

                OHPasteboard.OH_Pasteboard_Destroy(pasteboard);
            }
        }

        public static void SetText(string text)
        {
            OH_Pasteboard* pasteboard = OHPasteboard.OH_Pasteboard_Create();
            OH_UdmfData* data = OHUdmf.OH_UdmfData_Create();
            OH_UdmfRecord* record = OHUdmf.OH_UdmfRecord_Create();
            OH_UdsPlainText* plainText = OHUdmf.OH_UdsPlainText_Create();
            if (pasteboard == null || data == null || record == null || plainText == null)
            {
                Destroy(pasteboard, data, record, plainText);
                return;
            }

            IntPtr content = IntPtr.Zero;
            try
            {
                content = Marshal.StringToCoTaskMemUTF8(text ?? string.Empty);
                if (OHUdmf.OH_UdsPlainText_SetContent(plainText, (sbyte*)content) != Success || OHUdmf.OH_UdmfRecord_AddPlainText(record, plainText) != Success || OHUdmf.OH_UdmfData_AddRecord(data, record) != Success || OHPasteboard.OH_Pasteboard_SetData(pasteboard, data) != Success)
                {
                    Hilog.Error("WindEngine", "Failed to write text to the OpenHarmony pasteboard.");
                }
            }
            catch (Exception ex)
            {
                Hilog.Error("WindEngine", $"Failed to write OpenHarmony pasteboard: {ex}");
            }
            finally
            {
                if (content != IntPtr.Zero)
                {
                    Marshal.FreeCoTaskMem(content);
                }

                Destroy(pasteboard, data, record, plainText);
            }
        }

        private static void Destroy(OH_Pasteboard* pasteboard, OH_UdmfData* data, OH_UdmfRecord* record, OH_UdsPlainText* plainText)
        {
            if (plainText != null)
            {
                OHUdmf.OH_UdsPlainText_Destroy(plainText);
            }

            if (record != null)
            {
                OHUdmf.OH_UdmfRecord_Destroy(record);
            }

            if (data != null)
            {
                OHUdmf.OH_UdmfData_Destroy(data);
            }

            if (pasteboard != null)
            {
                OHPasteboard.OH_Pasteboard_Destroy(pasteboard);
            }
        }
    }
}
