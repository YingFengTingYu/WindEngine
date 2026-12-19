using System.Collections.Concurrent;

namespace WindEngine.Platforms.iOS.Legacy;

// Each session has a serial delegate queue. Only cancellation races with its
// callbacks. Retain the task until completion and serialize its release with Cancel.
internal static unsafe class LegacyHttpNative
{
    sealed class Operation(int id, bool redirect)
    {
        internal readonly int Id = id;
        internal readonly bool Redirect = redirect;
        internal nint Task;
        internal readonly MemoryStream Buffer = new();
        internal readonly Dictionary<string, string> Headers = new(StringComparer.OrdinalIgnoreCase);
        internal int Status, Code;
        internal string? Failure;
        internal void Fail(Exception e, int code)
        {
            if (Failure != null) return;
            Failure = e.Message;
            Code = code;
        }
    }
    static readonly ConcurrentDictionary<nint, Operation> sessions = new();
    static readonly ConcurrentDictionary<int, Operation> requests = new();
    static readonly Lazy<nint> receiver = new(() =>
    {
        Register("WindSessionDelegate", "NSObject", ["NSURLSessionDataDelegate", "NSURLSessionTaskDelegate", "NSURLSessionDelegate"],
            ("URLSession:didReceiveChallenge:completionHandler:", (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, void>)&SessionChallenge, "v@:@@@?"),
            ("URLSession:task:didReceiveChallenge:completionHandler:", (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, nint, void>)&TaskChallenge, "v@:@@@@?"),
            ("URLSession:task:willPerformHTTPRedirection:newRequest:completionHandler:", (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, nint, nint, void>)&Redirect, "v@:@@@@@?"),
            ("URLSession:dataTask:didReceiveResponse:completionHandler:", (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, nint, void>)&Response, "v@:@@@@?"),
            ("URLSession:dataTask:didReceiveData:", (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, void>)&Data, "v@:@@@"),
            ("URLSession:task:didCompleteWithError:", (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, void>)&Complete, "v@:@@@"));
        return New("WindSessionDelegate");
    });

    internal static void Start(int id, string url, string method, Dictionary<string, string> headers, byte[] body, bool redirect)
    {
        using var pool = new AutoreleasePool();
        nint address = NSURL.URLWithString(ObjC.String(url));
        if (address == 0) throw new HttpRequestException("Invalid URL.");
        nint request = NSObject.Autorelease(NSObject.MutableCopy(NSURLRequest.RequestWithURL(address)));
        NSMutableURLRequest.SetHTTPMethod(request, ObjC.String(method));
        if (body.Length != 0)
        {
            fixed (byte* p = body)
                NSMutableURLRequest.SetHTTPBody(request, NSData.DataWithBytes((nint)p, (nuint)body.Length));
        }
        foreach (var header in headers)
            NSMutableURLRequest.SetValue(request, ObjC.String(header.Value), ObjC.String(header.Key));
        NSMutableURLRequest.SetValue(request, ObjC.String("gzip, deflate"), ObjC.String("Accept-Encoding"));
        var config = NSURLSessionConfiguration.EphemeralSessionConfiguration();
        NSURLSessionConfiguration.SetTLSMinimumSupportedProtocol(config, 8); // kTLSProtocol12
        NSURLSessionConfiguration.SetHTTPShouldSetCookies(config, 0);
        NSURLSessionConfiguration.SetHTTPCookieStorage(config, 0);
        NSURLSessionConfiguration.SetURLCache(config, 0);
        NSURLSessionConfiguration.SetTimeoutIntervalForResource(config, 100);
        var op = new Operation(id, redirect);
        nint session = NSObject.Retain(NSURLSession.SessionWithConfiguration(config, receiver.Value, 0));
        if (session == 0) throw new HttpRequestException("Cannot create NSURLSession.");
        sessions[session] = op;
        try
        {
            op.Task = NSObject.Retain(NSURLSession.DataTaskWithRequest(session, request));
            if (op.Task == 0) throw new HttpRequestException("Cannot create NSURLSessionDataTask.");
            requests[id] = op;
            NSURLSessionTask.Resume(op.Task);
        }
        catch
        {
            if (sessions.TryRemove(session, out _)) Release(session, op, true);
            throw;
        }
    }

    static void Release(nint session, Operation op, bool cancel)
    {
        requests.TryRemove(op.Id, out _);
        lock (op)
        {
            NSObject.Release(op.Task);
            op.Task = 0;
        }
        op.Buffer.Dispose();
        try
        {
            if (cancel) NSURLSession.InvalidateAndCancel(session);
            else NSURLSession.FinishTasksAndInvalidate(session);
        }
        finally { NSObject.Release(session); }
    }

    internal static void Cancel(int id)
    {
        if (!requests.TryGetValue(id, out var op)) return;
        try
        {
            using var pool = new AutoreleasePool();
            lock (op) { if (op.Task != 0) NSURLSessionTask.Cancel(op.Task); }
        }
        catch (Exception e) { Console.Error.WriteLine(e); }
    }

    [UnmanagedCallersOnly]
    static void SessionChallenge(nint self, nint cmd, nint session, nint challenge, nint completion) =>
        Challenge(session, challenge, completion);
    [UnmanagedCallersOnly]
    static void TaskChallenge(nint self, nint cmd, nint session, nint task, nint challenge, nint completion) =>
        Challenge(session, challenge, completion);

    static void Challenge(nint session, nint challenge, nint completion)
    {
        nint disposition = 2, credential = 0; // Cancel unless explicitly accepted.
        try
        {
            if (!sessions.ContainsKey(session)) return;
            nint space = NSURLAuthenticationChallenge.ProtectionSpace(challenge);
            if (ObjC.Text(NSURLProtectionSpace.AuthenticationMethod(space)) != ObjC.Text(Field("NSURLAuthenticationMethodServerTrust")))
            {
                disposition = 1; // PerformDefaultHandling
                return;
            }
            nint trust = NSURLProtectionSpace.ServerTrust(space);
            LegacyTrust.Evaluate(trust, NSURLProtectionSpace.Host(space));
            credential = NSURLCredential.CredentialForTrust(trust);
            if (credential == 0) throw new HttpRequestException("Could not create the server trust credential.");
            disposition = 0;
        }
        catch (Exception e) { if (sessions.TryGetValue(session, out var op)) op.Fail(e, -1202); }
        finally { LegacyInvokeChallenge(completion, disposition, credential); }
    }

    static (string Scheme, string Host, nint Port) Origin(nint request)
    {
        nint url = NSURLRequest.URL(request);
        string? scheme = ObjC.Text(NSURL.Scheme(url))?.ToLowerInvariant();
        string? host = ObjC.Text(NSURL.Host(url))?.ToLowerInvariant();
        if (scheme is not ("https" or "http") || string.IsNullOrEmpty(host))
            throw new HttpRequestException("Invalid redirect URL.");
        nint port = NSURL.Port(url);
        return (scheme, host, port != 0 ? NSNumber.IntegerValue(port) : scheme == "https" ? 443 : 80);
    }

    [UnmanagedCallersOnly]
    static void Redirect(nint self, nint cmd, nint session, nint task, nint response, nint request, nint completion)
    {
        nint result = 0;
        try
        {
            if (!sessions.TryGetValue(session, out var op) || !op.Redirect) return;
            var previous = Origin(NSURLSessionTask.CurrentRequest(task));
            var next = Origin(request);
            if (previous.Scheme == "https" && next.Scheme != "https")
                throw new HttpRequestException("Refused an HTTPS redirect to an insecure URL.");
            if (previous != next)
            {
                request = NSObject.Autorelease(NSObject.MutableCopy(request));
                NSMutableURLRequest.SetValue(request, 0, ObjC.String("Authorization"));
                NSMutableURLRequest.SetValue(request, 0, ObjC.String("Cookie"));
            }
            result = request;
        }
        catch (Exception e) { if (sessions.TryGetValue(session, out var op)) op.Fail(e, -1202); }
        finally { LegacyInvokeObject(completion, result); }
    }

    [UnmanagedCallersOnly]
    static void Response(nint self, nint cmd, nint session, nint task, nint response, nint completion)
    {
        nint disposition = 0;
        try
        {
            if (!sessions.TryGetValue(session, out var op)) return;
            if (NSObject.IsKindOfClass(response, Class("NSHTTPURLResponse")) == 0 ||
                NSURLResponse.ExpectedContentLength(response) > LegacyHttpHandler.MaximumBytes)
                throw new HttpRequestException("Invalid HTTP response or over 16 MiB.");
            op.Status = (int)NSHTTPURLResponse.StatusCode(response);
            nint fields = NSHTTPURLResponse.AllHeaderFields(response);
            nint keys = NSDictionary.AllKeys(fields);
            nuint count = NSArray.Count(keys);
            for (nuint i = 0; i < count; ++i)
            {
                nint key = NSArray.ObjectAtIndex(keys, i);
                string? name = ObjC.Text(NSObject.Description(key));
                // NSURLSession already decodes supported content encodings.
                if (string.IsNullOrEmpty(name) || name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("Content-Encoding", StringComparison.OrdinalIgnoreCase)) continue;
                op.Headers[name] = ObjC.Text(NSObject.Description(NSDictionary.ObjectForKey(fields, key))) ?? "";
            }
            disposition = 1;
        }
        catch (Exception e) { if (sessions.TryGetValue(session, out var op)) op.Fail(e, -1103); }
        finally { LegacyInvokeDisposition(completion, disposition); }
    }

    [UnmanagedCallersOnly]
    static void Data(nint self, nint cmd, nint session, nint task, nint data)
    {
        if (!sessions.TryGetValue(session, out var op)) return;
        try
        {
            nuint length = NSData.Length(data);
            if (length > (nuint)(LegacyHttpHandler.MaximumBytes - op.Buffer.Length))
                throw new HttpRequestException("The HTTP response exceeds the 16 MiB limit.");
            op.Buffer.Write(new ReadOnlySpan<byte>((void*)NSData.Bytes(data), (int)length));
        }
        catch (Exception e)
        {
            op.Fail(e, -1103);
            Cancel(op.Id);
        }
    }

    [UnmanagedCallersOnly]
    static void Complete(nint self, nint cmd, nint session, nint task, nint error)
    {
        if (!sessions.TryRemove(session, out var op)) return;
        try
        {
            if (op.Failure == null && error != 0)
            {
                op.Code = (int)NSError.Code(error);
                op.Failure = $"{ObjC.Text(NSError.Domain(error))}: {op.Code} {ObjC.Text(NSError.LocalizedDescription(error))}";
            }
            LegacyHttpHandler.Completed(op.Id, op.Status, op.Buffer.ToArray(), op.Headers, op.Failure, op.Code);
        }
        catch (Exception e) { LegacyHttpHandler.Completed(op.Id, 0, [], op.Headers, e.Message, -1); }
        finally
        {
            try { Release(session, op, false); }
            catch (Exception e) { Console.Error.WriteLine(e); }
        }
    }
}
