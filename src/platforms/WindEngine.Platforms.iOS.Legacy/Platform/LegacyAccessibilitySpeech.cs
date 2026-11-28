using WindEngine;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.iOS.Legacy
{
    internal static unsafe class LegacyAccessibilitySpeech
    {
        private static readonly Lazy<Task<IReadOnlyList<AccessibilityVoice>>> catalog = new(LoadVoicesAsync);
        internal static bool IsSupported => catalog.Value.IsCompletedSuccessfully && catalog.Value.Result.Count > 0;
        internal static Task<IReadOnlyList<AccessibilityVoice>> GetVoicesAsync() => catalog.Value;
        internal static IAccessibilityOutput CreateOutput() => IsSupported
            ? new ThreadedAccessibilityOutput(() => new SpeechVoice()) : UnsupportedAccessibilityOutput.Instance;

        private static Task<IReadOnlyList<AccessibilityVoice>> LoadVoicesAsync()
        {
            TaskCompletionSource<IReadOnlyList<AccessibilityVoice>> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                Post(() =>
                {
                    List<AccessibilityVoice> voices = new();
                    GCHandle context = GCHandle.Alloc(voices);
                    try
                    {
                        completion.SetResult(WindLegacy_SpeechEnumerate(GCHandle.ToIntPtr(context), &AddVoice) != 0
                            ? voices : Array.Empty<AccessibilityVoice>());
                    }
                    catch { completion.SetResult(Array.Empty<AccessibilityVoice>()); }
                    finally { context.Free(); }
                });
            }
            catch { completion.SetResult(Array.Empty<AccessibilityVoice>()); }
            return completion.Task;
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static int AddVoice(nint context, nint id, nint name, nint language, int quality)
        {
            try
            {
                List<AccessibilityVoice> voices = (List<AccessibilityVoice>)GCHandle.FromIntPtr(context).Target!;
                voices.Add(new(Marshal.PtrToStringUTF8(id) ?? "", Marshal.PtrToStringUTF8(name) ?? "",
                    Marshal.PtrToStringUTF8(language) ?? "", quality));
                return 1;
            }
            catch { return 0; }
        }

        private static void Post(Action action)
        {
            // The render queue pauses in the background; use the system main
            // queue so stop/dispose still execute after the app loses focus.
            GCHandle context = GCHandle.Alloc(action);
            try { WindLegacy_SpeechDispatch(&RunPosted, GCHandle.ToIntPtr(context)); }
            catch { context.Free(); throw; }
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void RunPosted(nint pointer)
        {
            GCHandle context = GCHandle.FromIntPtr(pointer);
            try { ((Action)context.Target!)(); }
            catch (Exception exception) { System.Diagnostics.Debug.WriteLine($"Legacy speech dispatch: {exception.GetType().Name}"); }
            finally { context.Free(); }
        }

        private sealed class SpeechVoice : MainThreadSpeechVoice, IAccessibilitySpeechVoice
        {
            private nint handle;
            private int updatePending;
            internal SpeechVoice() : base(Post) { Initialize(); }

            protected override void InitializeOnHost()
            {
                handle = WindLegacy_SpeechCreate();
                if (handle == 0) { Unavailable(); }
                else { Ready(); }
            }

            public void Update()
            {
                if (!IsSpeaking || Interlocked.Exchange(ref updatePending, 1) != 0) { return; }
                Dispatch(() =>
                {
                    try { if (handle != 0) { Finished(WindLegacy_SpeechCompleted(handle)); } }
                    finally { Volatile.Write(ref updatePending, 0); }
                });
            }

            protected override void SpeakOnHost(string text, AccessibilitySpeechSettings settings, long requestId)
            {
                if (WindLegacy_SpeechSpeak(handle, text, settings.Language, settings.VoiceId, settings.Volume, settings.Rate, requestId) == 0)
                {
                    Unavailable();
                }
            }

            protected override void StopOnHost() { if (handle != 0) { WindLegacy_SpeechStop(handle); } }
            protected override void DisposeOnHost()
            {
                if (handle == 0) { return; }
                WindLegacy_SpeechDispose(handle);
                handle = 0;
            }
        }

        [DllImport("__Internal")] private static extern void WindLegacy_SpeechDispatch(delegate* unmanaged[Cdecl]<nint, void> callback, nint context);
        [DllImport("__Internal")] private static extern int WindLegacy_SpeechEnumerate(nint context, delegate* unmanaged[Cdecl]<nint, nint, nint, nint, int, int> add);
        [DllImport("__Internal")] private static extern nint WindLegacy_SpeechCreate();
        [DllImport("__Internal")]
        private static extern int WindLegacy_SpeechSpeak(nint handle,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string text, [MarshalAs(UnmanagedType.LPUTF8Str)] string language,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string identifier, int volume, int rate, long request);
        [DllImport("__Internal")] private static extern long WindLegacy_SpeechCompleted(nint handle);
        [DllImport("__Internal")] private static extern void WindLegacy_SpeechStop(nint handle);
        [DllImport("__Internal")] private static extern void WindLegacy_SpeechDispose(nint handle);
    }
}