#if NETSTANDARD2_1
using System.Net.Http;

namespace WindEngine.Compatibility;

internal static class PortableExtensions
{
    public static void ReadExactly(this Stream stream, Span<byte> buffer)
    {
        while (!buffer.IsEmpty)
        {
            int count = stream.Read(buffer);
            if (count == 0) throw new EndOfStreamException();
            buffer = buffer[count..];
        }
    }

    public static void ReadExactly(this Stream stream, byte[] buffer, int offset, int count) =>
        stream.ReadExactly(buffer.AsSpan(offset, count));

    public static async Task WaitAsync(this Task task, CancellationToken token)
    {
        if (task.IsCompleted || !token.CanBeCanceled) { await task.ConfigureAwait(false); return; }
        token.ThrowIfCancellationRequested();
        var stopped = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = token.UnsafeRegister(state => ((TaskCompletionSource<bool>)state).TrySetResult(true), stopped);
        if (await Task.WhenAny(task, stopped.Task).ConfigureAwait(false) == stopped.Task) token.ThrowIfCancellationRequested();
        await task.ConfigureAwait(false);
    }

    public static async Task<T> WaitAsync<T>(this Task<T> task, CancellationToken token)
    {
        await ((Task)task).WaitAsync(token).ConfigureAwait(false);
        return await task.ConfigureAwait(false);
    }

    public static CancellationTokenRegistration UnsafeRegister(this CancellationToken token, Action<object> callback, object state)
    {
        if (ExecutionContext.IsFlowSuppressed()) return token.Register(callback, state);
        using (ExecutionContext.SuppressFlow()) return token.Register(callback, state);
    }

    public static async Task<byte[]> GetByteArrayAsync(this HttpClient client, Uri uri, CancellationToken token)
    {
        using var response = await client.GetAsync(uri, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
    }

    public static Task<Stream> ReadAsStreamAsync(this HttpContent content, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return content.ReadAsStreamAsync();
    }

    public static bool Contains<T>(this ReadOnlySpan<T> span, T value) where T : IEquatable<T> => span.IndexOf(value) >= 0;
    public static bool Contains<T>(this Span<T> span, T value) where T : IEquatable<T> => span.IndexOf(value) >= 0;
    public static int IndexOfAnyInRange(this ReadOnlySpan<char> span, char low, char high)
    {
        for (int i = 0; i < span.Length; i++) if (BclCompat.ReadAt(span,i) >= low && BclCompat.ReadAt(span,i) <= high) return i;
        return -1;
    }
    public static bool ContainsAnyInRange(this ReadOnlySpan<char> span, char low, char high) => span.IndexOfAnyInRange(low, high) >= 0;
    public static void Sort(this Span<int> span)
    {
        for (int i = 1; i < span.Length; ++i)
        {
            int value = span[i], pos = i;
            while (pos > 0 && span[pos - 1] > value) { span[pos] = span[pos - 1]; pos--; }
            span[pos] = value;
        }
    }

    public static IEnumerable<T> DistinctBy<T, TKey>(this IEnumerable<T> values, Func<T, TKey> key)
    {
        var seen = new HashSet<TKey>();
        foreach (var value in values) if (seen.Add(key(value))) yield return value;
    }

    public static IEnumerable<T> Order<T>(this IEnumerable<T> values) => values.OrderBy(value => value);

    public static T MinBy<T, TKey>(this IEnumerable<T> values, Func<T, TKey> key)
    {
        using var cursor = values.GetEnumerator();
        if (!cursor.MoveNext())
        {
            if (default(T) is null) return default;
            throw new InvalidOperationException("Sequence contains no elements.");
        }
        T best = cursor.Current;
        TKey bestKey = key(best);
        while (cursor.MoveNext())
        {
            T item = cursor.Current;
            TKey itemKey = key(item);
            if (Comparer<TKey>.Default.Compare(itemKey, bestKey) < 0) { best = item; bestKey = itemKey; }
        }
        return best;
    }
    public static Dictionary<TKey, TValue> ToDictionary<TKey, TValue>(this IEnumerable<KeyValuePair<TKey, TValue>> pairs)
        => pairs.ToDictionary(pair => pair.Key, pair => pair.Value);
}
#endif
