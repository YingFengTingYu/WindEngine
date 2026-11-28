#import <Foundation/Foundation.h>
#include "legacy_trust.h"

static NSArray* anchors;
static NSString* anchorDirectory;
@interface LegacyTrustConfiguration : NSObject
@end
@implementation LegacyTrustConfiguration
@end

int WindLegacyTrust_Initialize(const char* directory, char* error, int capacity)
{
    @autoreleasepool {
        @synchronized ([LegacyTrustConfiguration class]) {
            NSString* path = [NSString stringWithUTF8String:directory];
            if (anchors) {
                if ([path isEqualToString:anchorDirectory]) { return 1; }
                snprintf(error, capacity, "Trust configuration was already initialized.");
                return 0;
            }
            NSError* failure = nil;
            NSArray* files = [[NSFileManager defaultManager] contentsOfDirectoryAtPath:path error:&failure];
            if (!files) {
                snprintf(error, capacity, "Cannot read bundled trust anchors: %s", failure.localizedDescription.UTF8String);
                return 0;
            }
            NSMutableArray* loaded = [NSMutableArray array];
            for (NSString* name in files) {
                if (![name.pathExtension.lowercaseString isEqualToString:@"cer"]) { continue; }
                NSData* data = [NSData dataWithContentsOfFile:[path stringByAppendingPathComponent:name]];
                SecCertificateRef certificate = data ? SecCertificateCreateWithData(NULL, (__bridge CFDataRef)data) : NULL;
                if (!certificate) {
                    snprintf(error, capacity, "Invalid bundled trust anchor: %s", name.UTF8String);
                    return 0;
                }
                [loaded addObject:CFBridgingRelease(certificate)];
            }
            anchors = [loaded copy];
            anchorDirectory = [path copy];
            return 1;
        }
    }
}

int WindLegacyTrust_Evaluate(SecTrustRef trust, const char* hostname, char* error, size_t capacity)
{
    @autoreleasepool {
        if (!trust || !hostname || !hostname[0]) {
            snprintf(error, capacity, "Missing server trust or hostname.");
            return 0;
        }
        NSString* host = [NSString stringWithUTF8String:hostname];
        SecPolicyRef policy = SecPolicyCreateSSL(true, (__bridge CFStringRef)host);
        if (!policy) {
            snprintf(error, capacity, "Cannot create the server certificate policy.");
            return 0;
        }
        CFArrayRef existingPolicies = NULL;
        OSStatus status = SecTrustCopyPolicies(trust, &existingPolicies);
        if (status == errSecSuccess) {
            NSMutableArray* policies = [(__bridge NSArray*)existingPolicies mutableCopy];
            [policies addObject:(__bridge id)policy];
            status = SecTrustSetPolicies(trust, (__bridge CFArrayRef)policies);
        }
        if (existingPolicies) { CFRelease(existingPolicies); }
        CFRelease(policy);
        // The server must supply its intermediates; do not block a network callback
        // while trying to fetch certificates or revocation data over another connection.
        if (status == errSecSuccess) { status = SecTrustSetNetworkFetchAllowed(trust, false); }
        NSArray* roots;
        @synchronized ([LegacyTrustConfiguration class]) { roots = anchors; }
        if (status == errSecSuccess && roots.count != 0) {
            status = SecTrustSetAnchorCertificates(trust, (__bridge CFArrayRef)roots);
            if (status == errSecSuccess) { status = SecTrustSetAnchorCertificatesOnly(trust, false); }
        }
        SecTrustResultType result = kSecTrustResultInvalid;
        if (status == errSecSuccess) { status = SecTrustEvaluate(trust, &result); }
        if (status == errSecSuccess && (result == kSecTrustResultProceed || result == kSecTrustResultUnspecified)) {
            return 1;
        }
        snprintf(error, capacity, "Certificate validation failed for %s (OSStatus=%d, trust=%u, chain=%ld).",
                 hostname, (int)status, (unsigned)result, (long)SecTrustGetCertificateCount(trust));
        return 0;
    }
}
