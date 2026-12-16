using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Xna.Framework.GamerServices;
using WindEngine.App.Services;

namespace WindEngine.Platforms.WP7
{
    internal sealed class PhoneInteraction : IDisposable
    {
        private sealed class Message
        {
            internal readonly TaskCompletionSource<bool> Result = new();
            internal string Title, Body;
        }

        private readonly Queue<Message> pending = new();
        private Message current;
        private bool closed;

        internal bool Showing => current != null;

        internal SystemInteraction Create() => new(
            () => Task.FromException<PickedFile>(new PlatformNotSupportedException("WP7 has no general file picker.")),
            (_, _) => Task.FromException<bool>(new PlatformNotSupportedException("WP7 has no general file exporter.")),
            _ => Task.FromResult(false),
            (title, error) => Enqueue(title, error.Message));

        private Task Enqueue(string title, string body)
        {
            lock (pending)
            {
                if (closed) return Task.FromException(new ObjectDisposedException(nameof(PhoneInteraction)));
                var message = new Message { Title = title, Body = body };
                pending.Enqueue(message);
                return message.Result.Task;
            }
        }

        // Only the game thread opens Guide UI, and never from inside an engine callback.
        internal bool Pump()
        {
            if (current != null && current.Result.Task.IsCompleted) current = null;
            if (current != null) return true;
            lock (pending)
            {
                if (pending.Count == 0 || closed) return false;
                if (Guide.IsVisible) return true;
                current = pending.Dequeue();
            }
            var message = current;
            try
            {
                Guide.BeginShowMessageBox(message.Title, message.Body, new[] { "OK" }, 0, MessageBoxIcon.Error, result =>
                {
                    try { Guide.EndShowMessageBox(result); message.Result.TrySetResult(true); }
                    catch (Exception error) { message.Result.TrySetException(error); }
                }, null);
            }
            catch (Exception error) { message.Result.TrySetException(error); }
            return true;
        }

        public void Dispose()
        {
            lock (pending)
            {
                closed = true;
                while (pending.Count != 0) pending.Dequeue().Result.TrySetCanceled();
                current?.Result.TrySetCanceled();
            }
        }
    }
}
