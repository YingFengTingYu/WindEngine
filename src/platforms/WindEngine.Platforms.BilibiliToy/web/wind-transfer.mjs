// The Toy CDN can accept a request and then stall. Limit time without bytes, not total download
// duration, and keep lease cancellation distinct from a recoverable network failure.
export async function fetchWithIdleTimeout(url, options = {}, idleMs = 10000) {
    const source = options.signal;
    source?.throwIfAborted();
    const controller = new AbortController();
    const cancel = () => controller.abort(source.reason);
    const expire = () => controller.abort(new DOMException('Toy download stalled', 'TimeoutError'));
    let timer = setTimeout(expire, idleMs);
    function finish() {
        clearTimeout(timer);
        source?.removeEventListener('abort', cancel);
    }
    source?.addEventListener('abort', cancel, { once: true });
    try {
        const response = await fetch(url, { ...options, signal: controller.signal });
        if (!response.ok || !response.body?.getReader) {
            finish();
            return response;
        }
        const reader = response.body.getReader();
        const stream = new ReadableStream({
            async pull(output) {
                // Keep the watchdog active only while waiting for the network, never while a
                // consumer has paused reading a prefetched response.
                clearTimeout(timer);
                timer = setTimeout(expire, idleMs);
                try {
                    const { value, done } = await reader.read();
                    clearTimeout(timer);
                    if (done) {
                        finish();
                        output.close();
                    } else output.enqueue(value);
                } catch (error) {
                    finish();
                    output.error(controller.signal.reason ?? error);
                }
            },
            cancel(reason) {
                finish();
                return reader.cancel(reason);
            }
        });
        return new Response(stream, {status: response.status, statusText: response.statusText, headers: response.headers});
    } catch (error) {
        finish();
        throw controller.signal.reason ?? error;
    }
}

export function transientDownload(error) {
    // fetch() reports dropped connections as TypeError. Never retry explicit lease cancellation.
    return error instanceof TypeError || error?.name === 'TimeoutError';
}
