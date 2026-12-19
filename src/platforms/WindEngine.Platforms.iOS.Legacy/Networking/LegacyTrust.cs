namespace WindEngine.Platforms.iOS.Legacy;

internal static class LegacyTrust
{
    [DllImport("__Internal")] static extern void CFRelease(nint obj);
    [DllImport("__Internal")] static extern nint SecCertificateCreateWithData(nint allocator, nint data);
    [DllImport("__Internal")] static extern nint SecPolicyCreateSSL(byte server, nint hostname);
    [DllImport("__Internal")] static extern int SecTrustCopyPolicies(nint trust, out nint policies);
    [DllImport("__Internal")] static extern int SecTrustSetPolicies(nint trust, nint policies);
    [DllImport("__Internal")] static extern int SecTrustSetNetworkFetchAllowed(nint trust, byte allowed);
    [DllImport("__Internal")] static extern int SecTrustSetAnchorCertificates(nint trust, nint anchors);
    [DllImport("__Internal")] static extern int SecTrustSetAnchorCertificatesOnly(nint trust, byte only);
    [DllImport("__Internal")] static extern int SecTrustEvaluate(nint trust, out uint result);
    [DllImport("__Internal")] static extern nint SecTrustGetCertificateCount(nint trust);

    // Immutable after initialization. Keep the anchors alive across sessions.
    static readonly Lazy<nint> anchors = new(Load);
    internal static void Initialize() => _ = anchors.Value;

    static unsafe nint Load()
    {
        using var pool = new AutoreleasePool();
        var roots = New("NSMutableArray");
        try
        {
            foreach (string path in Directory.EnumerateFiles(Path.Combine(ManagedHost.Bundle, "wind-https-trust"), "*.cer"))
            {
                byte[] data = File.ReadAllBytes(path);
                fixed (byte* p = data)
                {
                    nint certificate = SecCertificateCreateWithData(0, NSData.DataWithBytes((nint)p, (nuint)data.Length));
                    if (certificate == 0) throw new IOException("Invalid bundled trust anchor: " + Path.GetFileName(path));
                    try { NSMutableArray.AddObject(roots, certificate); }
                    finally { CFRelease(certificate); }
                }
            }
            return roots;
        }
        catch { NSObject.Release(roots); throw; }
    }

    static void Check(int status)
    {
        if (status != 0) throw new HttpRequestException($"Certificate validation failed (OSStatus={status}).");
    }

    internal static void Evaluate(nint trust, nint hostname)
    {
        if (trust == 0 || string.IsNullOrEmpty(ObjC.Text(hostname))) throw new HttpRequestException("Missing server trust or hostname.");
        nint policy = SecPolicyCreateSSL(1, hostname);
        if (policy == 0) throw new HttpRequestException("Cannot create the server certificate policy.");
        nint existing = 0;
        try
        {
            Check(SecTrustCopyPolicies(trust, out existing));
            nint policies = NSObject.MutableCopy(existing);
            if (policies == 0) throw new HttpRequestException("Unable to copy trust policies.");
            try
            {
                NSMutableArray.AddObject(policies, policy);
                Check(SecTrustSetPolicies(trust, policies));
            }
            finally { NSObject.Release(policies); }
        }
        finally
        {
            if (existing != 0) CFRelease(existing);
            CFRelease(policy);
        }
        // Do not re-enter the network from the authentication callback.
        Check(SecTrustSetNetworkFetchAllowed(trust, 0));
        if (NSArray.Count(anchors.Value) != 0)
        {
            Check(SecTrustSetAnchorCertificates(trust, anchors.Value));
            Check(SecTrustSetAnchorCertificatesOnly(trust, 0));
        }
        Check(SecTrustEvaluate(trust, out uint result));
        if (result is not (1 or 4)) // kSecTrustResultProceed, kSecTrustResultUnspecified
            throw new HttpRequestException($"Certificate validation failed for {ObjC.Text(hostname)} (trust={result}, chain={SecTrustGetCertificateCount(trust)}).");
    }
}
