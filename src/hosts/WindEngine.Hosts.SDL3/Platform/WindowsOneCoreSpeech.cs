using WindEngine;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace WindEngine.Hosts.SDL3
{

    // 仅在支持 OneCore 语速接口的系统上加载 WinRT，旧系统继续使用 SAPI。
    // 所有接口由调用线程创建、查询和释放；不使用动态 COM 或 C#/WinRT 运行时。
    internal sealed unsafe class WindowsOneCoreSpeech : IDisposable
    {
        private const string RuntimeClass = "Windows.Media.SpeechSynthesis.SpeechSynthesizer";
        private static readonly Guid SynthesizerId = new("ce9f7c76-97f4-4ced-ad68-d51c458e45c6");
        private static readonly Guid InstalledVoicesId = new("7d526ecc-7533-4c3f-85be-888c2baeebdc");
        private static readonly Guid AsyncInfoId = new("00000036-0000-0000-C000-000000000046");
        private static readonly Guid ClosableId = new("30d5a829-7fa4-4026-83bb-d75bae4ea99e");
        private static readonly Guid StreamId = new("0000000c-0000-0000-C000-000000000046");
        private nint synthesizer;
        private nint options;
        private nint operation;
        private nint operationInfo;
        private bool initialized;

        internal static bool IsSupported => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 16299);
        internal bool HasPendingSynthesis => operation != 0;
        internal static bool IsVoiceId(string id) => id?.Contains("\\Speech_OneCore\\", StringComparison.OrdinalIgnoreCase) == true;

        internal WindowsOneCoreSpeech()
        {
            if (!IsSupported) { throw new PlatformNotSupportedException(); }
            Check(RoInitialize(1));
            initialized = true;
            nint className = 0;
            nint instance = 0;
            nint synthesizer2 = 0;
            nint baseOptions = 0;
            bool created = false;
            try
            {
                className = CreateString(RuntimeClass);
                Check(RoActivateInstance(className, out instance));
                synthesizer = Query(instance, SynthesizerId);
                synthesizer2 = Query(instance, new("a7c5ecb2-4339-4d6a-bbf8-c7a4f1544c2e"));
                Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Table(synthesizer2)[6])(synthesizer2, &baseOptions));
                options = Query(baseOptions, new("1cbef60e-119c-4bed-b118-d250c3a25793"));
                created = true;
            }
            finally
            {
                Release(baseOptions);
                Release(synthesizer2);
                Release(instance);
                WindowsDeleteString(className);
                if (!created) { Dispose(); }
            }
        }

        internal static IReadOnlyList<AccessibilityVoice> GetInstalledVoices()
        {
            if (!IsSupported) { return Array.Empty<AccessibilityVoice>(); }
            bool initialized = false;
            try
            {
                Check(RoInitialize(1));
                initialized = true;
                List<AccessibilityVoice> voices = new();
                VisitVoices(voice =>
                {
                    voices.Add(new(ReadString(voice, 7), WindowsAccessibilityOutput.GetVoiceDisplayName(ReadString(voice, 6)), ReadString(voice, 8)));
                    return true;
                });
                return voices.ToArray();
            }
            catch (Exception exception)
            {
                System.Diagnostics.Debug.WriteLine($"Accessibility OneCore catalog: {exception.GetType().Name}");
                return Array.Empty<AccessibilityVoice>();
            }
            finally { if (initialized) { RoUninitialize(); } }
        }

        internal bool SelectVoice(string id)
        {
            bool found = false;
            VisitVoices(voice =>
            {
                if (!string.Equals(ReadString(voice, 7), id, StringComparison.OrdinalIgnoreCase)) { return true; }
                Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)Table(synthesizer)[8])(synthesizer, voice));
                found = true;
                return false;
            });
            return found;
        }

        internal void Start(string text, int rate)
        {
            Cancel();
            // 使用纯文本合成；语速独立设置，不把玩家文本拼接为 SSML。
            Check(((delegate* unmanaged[Stdcall]<nint, double, int>)Table(options)[9])(options, Math.Pow(2, Math.Clamp(rate, -10, 10) / 10d)));
            nint value = CreateString(text);
            try
            {
                fixed (nint* result = &operation)
                {
                    Check(((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)Table(synthesizer)[6])(synthesizer, value, result));
                }
                operationInfo = Query(operation, AsyncInfoId);
            }
            catch { Cancel(); throw; }
            finally { WindowsDeleteString(value); }
        }

        internal byte[] TakeCompletedAudio()
        {
            if (operation == 0) { return null; }
            int status = 0;
            Check(((delegate* unmanaged[Stdcall]<nint, int*, int>)Table(operationInfo)[7])(operationInfo, &status));
            if (status == 0) { return null; }
            nint result = 0;
            nint stream = 0;
            try
            {
                if (status == 2) { return null; }
                if (status == 3)
                {
                    int error = 0;
                    Check(((delegate* unmanaged[Stdcall]<nint, int*, int>)Table(operationInfo)[8])(operationInfo, &error));
                    Check(error);
                }
                Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Table(operation)[8])(operation, &result));
                Check(CreateStreamOverRandomAccessStream(result, in StreamId, out stream));
                using MemoryStream audio = new();
                byte[] buffer = new byte[32768];
                while (true)
                {
                    uint read = 0;
                    fixed (byte* data = buffer)
                    {
                        Check(((delegate* unmanaged[Stdcall]<nint, byte*, uint, uint*, int>)Table(stream)[3])(stream, data, (uint)buffer.Length, &read));
                    }
                    if (read == 0) { break; }
                    if (read > buffer.Length || audio.Length + read > 64 * 1024 * 1024) { throw new InvalidDataException("Speech audio is too large."); }
                    audio.Write(buffer, 0, (int)read);
                }
                return audio.ToArray();
            }
            finally
            {
                Release(stream);
                Close(result);
                Release(result);
                ReleaseOperation(cancel: false);
            }
        }

        internal void Cancel() => ReleaseOperation(cancel: true);

        private void ReleaseOperation(bool cancel)
        {
            if (operationInfo != 0)
            {
                // Cancel 只请求异步取消，不能紧接着 Close 仍在执行的合成任务。
                // 取消时仅释放持有的引用；确认终态并消费结果后才调用 Close。
                ((delegate* unmanaged[Stdcall]<nint, int>)Table(operationInfo)[cancel ? 9 : 10])(operationInfo);
            }
            Release(operationInfo);
            Release(operation);
            operationInfo = operation = 0;
        }

        public void Dispose()
        {
            Cancel();
            Release(options);
            options = 0;
            Close(synthesizer);
            Release(synthesizer);
            synthesizer = 0;
            if (initialized) { RoUninitialize(); initialized = false; }
        }

        private static void VisitVoices(Func<nint, bool> visitor)
        {
            nint className = CreateString(RuntimeClass);
            nint factory = 0;
            nint voices = 0;
            try
            {
                Check(RoGetActivationFactory(className, in InstalledVoicesId, out factory));
                Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Table(factory)[6])(factory, &voices));
                uint count = 0;
                Check(((delegate* unmanaged[Stdcall]<nint, uint*, int>)Table(voices)[7])(voices, &count));
                for (uint index = 0; index < count; index++)
                {
                    nint voice = 0;
                    try
                    {
                        Check(((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Table(voices)[6])(voices, index, &voice));
                        if (!visitor(voice)) { return; }
                    }
                    finally { Release(voice); }
                }
            }
            finally { Release(voices); Release(factory); WindowsDeleteString(className); }
        }

        private static string ReadString(nint instance, int slot)
        {
            nint text = 0;
            try
            {
                Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Table(instance)[slot])(instance, &text));
                char* characters = WindowsGetStringRawBuffer(text, out uint length);
                return length == 0 ? string.Empty : new string(characters, 0, checked((int)length));
            }
            finally { WindowsDeleteString(text); }
        }

        private static nint CreateString(string text)
        {
            fixed (char* characters = text)
            {
                Check(WindowsCreateString(characters, (uint)text.Length, out nint value));
                return value;
            }
        }

        private static nint Query(nint instance, Guid id)
        {
            nint result = 0;
            Check(((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Table(instance)[0])(instance, &id, &result));
            return result;
        }

        private static void Close(nint instance)
        {
            if (instance == 0) { return; }
            Guid id = ClosableId;
            nint closable = 0;
            if (((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Table(instance)[0])(instance, &id, &closable) >= 0)
            {
                ((delegate* unmanaged[Stdcall]<nint, int>)Table(closable)[6])(closable);
            }
            Release(closable);
        }

        private static nint* Table(nint instance) => *(nint**)instance;
        private static void Release(nint instance)
        {
            if (instance != 0) { ((delegate* unmanaged[Stdcall]<nint, uint>)Table(instance)[2])(instance); }
        }
        private static void Check(int result)
        {
            if (result < 0) { throw new COMException("OneCore speech operation failed.", result); }
        }

        // 按需解析入口，避免 NativeAOT 的静态导入让 XP 在启动时就加载不存在的 combase.dll。
        // 模块随进程存活；函数指针不会跨越模块卸载边界。
        private static class Api
        {
            static Api() { }
            private static readonly nint Combase = NativeLibrary.Load("combase.dll", typeof(WindowsOneCoreSpeech).Assembly, DllImportSearchPath.System32);
            private static readonly nint Shcore = NativeLibrary.Load("shcore.dll", typeof(WindowsOneCoreSpeech).Assembly, DllImportSearchPath.System32);
            internal static readonly nint Initialize = NativeLibrary.GetExport(Combase, "RoInitialize");
            internal static readonly nint Uninitialize = NativeLibrary.GetExport(Combase, "RoUninitialize");
            internal static readonly nint Activate = NativeLibrary.GetExport(Combase, "RoActivateInstance");
            internal static readonly nint Factory = NativeLibrary.GetExport(Combase, "RoGetActivationFactory");
            internal static readonly nint CreateString = NativeLibrary.GetExport(Combase, "WindowsCreateString");
            internal static readonly nint DeleteString = NativeLibrary.GetExport(Combase, "WindowsDeleteString");
            internal static readonly nint GetString = NativeLibrary.GetExport(Combase, "WindowsGetStringRawBuffer");
            internal static readonly nint CreateStream = NativeLibrary.GetExport(Shcore, "CreateStreamOverRandomAccessStream");
        }

        private static int RoInitialize(uint type) => ((delegate* unmanaged[Stdcall]<uint, int>)Api.Initialize)(type);
        private static void RoUninitialize() => ((delegate* unmanaged[Stdcall]<void>)Api.Uninitialize)();
        private static int WindowsDeleteString(nint value) => ((delegate* unmanaged[Stdcall]<nint, int>)Api.DeleteString)(value);
        private static int RoActivateInstance(nint name, out nint instance)
        {
            nint result = 0;
            int status = ((delegate* unmanaged[Stdcall]<nint, nint*, int>)Api.Activate)(name, &result);
            instance = result;
            return status;
        }
        private static int RoGetActivationFactory(nint name, in Guid id, out nint factory)
        {
            Guid iid = id;
            nint result = 0;
            int status = ((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Api.Factory)(name, &iid, &result);
            factory = result;
            return status;
        }
        private static int WindowsCreateString(char* text, uint length, out nint value)
        {
            nint result = 0;
            int status = ((delegate* unmanaged[Stdcall]<char*, uint, nint*, int>)Api.CreateString)(text, length, &result);
            value = result;
            return status;
        }
        private static char* WindowsGetStringRawBuffer(nint value, out uint length)
        {
            uint size = 0;
            char* text = ((delegate* unmanaged[Stdcall]<nint, uint*, char*>)Api.GetString)(value, &size);
            length = size;
            return text;
        }
        private static int CreateStreamOverRandomAccessStream(nint source, in Guid id, out nint stream)
        {
            Guid iid = id;
            nint result = 0;
            int status = ((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Api.CreateStream)(source, &iid, &result);
            stream = result;
            return status;
        }
    }
}
