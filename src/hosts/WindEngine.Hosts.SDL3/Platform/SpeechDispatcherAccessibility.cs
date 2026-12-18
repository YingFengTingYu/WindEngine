using WindEngine;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace WindEngine.Hosts.SDL3
{
    internal static class SpeechDispatcherAccessibility
    {
        private static readonly Lazy<Task<IReadOnlyList<AccessibilityVoice>>> catalog = new(() => Task.Run(Probe));
        private static int failed;
        internal static bool IsSupported => OperatingSystem.IsLinux() && Volatile.Read(ref failed) == 0 &&
            catalog.Value.IsCompletedSuccessfully && catalog.Value.Result.Count > 0;

        internal static Task<IReadOnlyList<AccessibilityVoice>> GetVoicesAsync() => catalog.Value;
        internal static IAccessibilityOutput CreateOutput() => IsSupported
            ? new ThreadedAccessibilityOutput(() => new SpeechDispatcherVoice(Connect(), () => Interlocked.Exchange(ref failed, 1)))
            : UnsupportedAccessibilityOutput.Instance;

        private static IReadOnlyList<AccessibilityVoice> Probe()
        {
            if (!OperatingSystem.IsLinux()) { return Array.Empty<AccessibilityVoice>(); }
            try
            {
                using SpeechDispatcherVoice voice = new(Connect());
                return voice.Voices;
            }
            catch { return Array.Empty<AccessibilityVoice>(); }
        }

        private static Stream Connect()
        {
            string address = Environment.GetEnvironmentVariable("SPEECHD_ADDRESS");
            string path;
            if (!string.IsNullOrEmpty(address))
            {
                if (!address.StartsWith("unix_socket:", StringComparison.Ordinal)) { throw new NotSupportedException("Only local speech sockets are supported."); }
                path = address.Substring("unix_socket:".Length);
            }
            else
            {
                string runtime = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
                path = string.IsNullOrEmpty(runtime) ? "" : Path.Combine(runtime, "speech-dispatcher", "speechd.sock");
                if (!File.Exists(path))
                {
                    string cache = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
                    if (string.IsNullOrEmpty(cache)) { cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache"); }
                    path = Path.Combine(cache, "speech-dispatcher", "speechd.sock");
                }
            }
            if (!Path.IsPathFullyQualified(path) || !File.Exists(path)) { throw new IOException("No speech dispatcher socket."); }
            Socket socket = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            try
            {
                using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(2));
                socket.ConnectAsync(new UnixDomainSocketEndPoint(path), timeout.Token).AsTask().GetAwaiter().GetResult();
                socket.SendTimeout = 2000;
                return new NetworkStream(socket, true);
            }
            catch { socket.Dispose(); throw; }
        }
    }

    /// <summary>只连接用户的本地 SSIP 服务；正文按纯文本传递，停读仅作用于当前连接。</summary>
    internal sealed class SpeechDispatcherVoice : IAccessibilitySpeechVoice
    {
        private readonly Stream stream;
        private readonly StreamReader reader;
        private readonly StreamWriter writer;
        private readonly Thread receiver;
        private readonly object gate = new();
        private readonly Queue<Reply> replies = new();
        private readonly HashSet<long> earlyCompletions = new();
        private readonly Action onFailure;
        private Exception failure;
        private long speaking;
        private bool awaitingMessage;
        private bool closed;
        private AccessibilitySpeechSettings? settings;
        internal IReadOnlyList<AccessibilityVoice> Voices { get; }
        public bool NeedsUpdate => true;
        public AccessibilityOutputState State { get { lock (gate) { return closed || failure != null ? AccessibilityOutputState.Unavailable : AccessibilityOutputState.Ready; } } }
        public bool IsSpeaking { get { lock (gate) { return speaking != 0 || awaitingMessage; } } }

        internal SpeechDispatcherVoice(Stream stream, Action onFailure = null)
        {
            this.stream = stream;
            this.onFailure = onFailure;
            reader = new StreamReader(stream, new UTF8Encoding(false, true), false, 1024, true);
            writer = new StreamWriter(stream, new UTF8Encoding(false), 1024, true) { NewLine = "\r\n", AutoFlush = true };
            receiver = new Thread(Receive) { IsBackground = true, Name = "Speech Dispatcher replies" };
            receiver.Start();
            try
            {
                Command("SET SELF CLIENT_NAME player:wind:accessibility");
                Command("SET SELF SSML_MODE off");
                Command("SET SELF PRIORITY MESSAGE");
                Command("SET SELF NOTIFICATION END on");
                Command("SET SELF NOTIFICATION CANCEL on");
                Voices = Command("LIST SYNTHESIS_VOICES").Lines.Select(line => line.Split('\t'))
                    .Where(parts => parts.Length >= 2 && parts[0].Length > 0 && !parts[0].Any(char.IsControl))
                    .Select(parts => new AccessibilityVoice(parts[0], parts[0], parts[1])).DistinctBy(voice => voice.Id).ToArray();
            }
            catch { Dispose(); throw; }
        }

        public void Configure(AccessibilitySpeechSettings value)
        {
            if (settings == value) { return; }
            Command("SET SELF VOLUME " + (Math.Clamp(value.Volume, 0, 100) * 2 - 100).ToString(CultureInfo.InvariantCulture));
            Command("SET SELF RATE " + (Math.Clamp(value.Rate, -10, 10) * 10).ToString(CultureInfo.InvariantCulture));
            string language = value.Language.Split('-')[0];
            if (language.Length > 0 && language.All(char.IsAsciiLetter)) { Command("SET SELF LANGUAGE " + language); }
            if (Voices.Any(voice => voice.Id == value.VoiceId)) { Command("SET SELF SYNTHESIS_VOICE " + value.VoiceId); }
            settings = value;
        }

        public void Speak(string text, bool interrupt)
        {
            if (interrupt) { Stop(); }
            Command("SPEAK", 230);
            lock (gate) { awaitingMessage = true; earlyCompletions.Clear(); }
            // SSIP 以单独的点行结束数据，因此必须对每一行的前导点转义。
            foreach (string line in text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\0", "").Split('\n'))
            {
                writer.WriteLine(line.StartsWith('.') ? "." + line : line);
            }
            writer.WriteLine(".");
            Reply reply = ReadReply();
            if (reply.Code != 225 || reply.Lines.Count == 0 || !long.TryParse(reply.Lines[0], out long id)) { throw new IOException("Invalid speech message reply."); }
            lock (gate)
            {
                speaking = earlyCompletions.Contains(id) ? 0 : id;
                awaitingMessage = false;
                earlyCompletions.Clear();
            }
        }

        public void Stop()
        {
            if (State == AccessibilityOutputState.Unavailable) { return; }
            Command("CANCEL SELF");
            lock (gate) { speaking = 0; awaitingMessage = false; earlyCompletions.Clear(); }
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (closed) { return; }
                closed = true;
                speaking = 0;
                Monitor.PulseAll(gate);
            }
            stream.Dispose();
            if (Thread.CurrentThread != receiver) { receiver.Join(250); }
            try { writer.Dispose(); }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
        }

        private Reply Command(string command, int expected = 0)
        {
            if (command.Any(char.IsControl)) { throw new ArgumentException("Invalid speech command."); }
            writer.WriteLine(command);
            Reply reply = ReadReply();
            if (reply.Code / 100 != 2 || expected != 0 && reply.Code != expected) { throw new IOException("Speech command rejected."); }
            return reply;
        }

        private Reply ReadReply()
        {
            lock (gate)
            {
                long deadline = Environment.TickCount64 + 2000;
                while (replies.Count == 0 && !closed && failure == null)
                {
                    int remaining = (int)Math.Max(0, deadline - Environment.TickCount64);
                    if (remaining == 0) { throw new TimeoutException("Speech dispatcher did not respond."); }
                    Monitor.Wait(gate, remaining);
                }
                if (failure != null || closed) { throw new IOException("Speech dispatcher disconnected.", failure); }
                return replies.Dequeue();
            }
        }

        private void Receive()
        {
            try
            {
                while (true)
                {
                    List<string> lines = new();
                    int code = 0;
                    while (true)
                    {
                        StringBuilder line = new();
                        int character;
                        while ((character = reader.Read()) != '\n')
                        {
                            if (character < 0) { throw new EndOfStreamException(); }
                            if (line.Length >= 8192) { throw new IOException("Oversized speech reply."); }
                            line.Append((char)character);
                        }
                        string value = line.ToString().TrimEnd('\r');
                        if (value.Length < 4 || !int.TryParse(value.AsSpan(0, 3), out int current) || code != 0 && current != code)
                        { throw new IOException("Invalid speech reply."); }
                        code = current;
                        if (value[3] == ' ') { break; }
                        if (value[3] != '-' || lines.Count >= 4096) { throw new IOException("Invalid speech reply continuation."); }
                        lines.Add(value.Substring(4));
                    }
                    lock (gate)
                    {
                        if (closed) { return; }
                        if (code >= 700)
                        {
                            if ((code == 702 || code == 703) && lines.Count > 0 && long.TryParse(lines[0], out long id))
                            {
                                if (speaking == id) { speaking = 0; }
                                if (awaitingMessage && earlyCompletions.Count < 16) { earlyCompletions.Add(id); }
                            }
                        }
                        else
                        {
                            if (replies.Count >= 16) { throw new IOException("Unexpected speech replies."); }
                            replies.Enqueue(new(code, lines));
                            Monitor.PulseAll(gate);
                        }
                    }
                }
            }
            catch (Exception exception)
            {
                lock (gate)
                {
                    if (!closed) { failure = exception; onFailure?.Invoke(); }
                    speaking = 0;
                    Monitor.PulseAll(gate);
                }
            }
            finally { reader.Dispose(); }
        }

        private readonly record struct Reply(int Code, List<string> Lines);
    }
}
