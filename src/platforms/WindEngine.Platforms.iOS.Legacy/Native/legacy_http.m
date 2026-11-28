#import <Foundation/Foundation.h>
#include "legacy_trust.h"

typedef void (*LegacyHttpCompletion)(int request, int status, const void* bytes, int length, const char* headers, const char* error, int errorCode);
static const NSUInteger MaximumResponseBytes = 16 * 1024 * 1024;

@interface LegacyHttpRequest : NSObject <NSURLSessionDataDelegate>
@property(nonatomic) int request;
@property(nonatomic) LegacyHttpCompletion completion;
@property(nonatomic,strong) NSURLSession* session;
@property(nonatomic,strong) NSURLSessionDataTask* task;
@property(nonatomic,strong) NSMutableData* data;
@property(nonatomic,strong) NSHTTPURLResponse* response;
@property(nonatomic,copy) NSString* failure;
@property(nonatomic) int failureCode;
@property(nonatomic) BOOL allowRedirect;
@end
static NSMutableDictionary* requests;

@implementation LegacyHttpRequest
- (void)URLSession:(NSURLSession*)session didReceiveChallenge:(NSURLAuthenticationChallenge*)challenge completionHandler:(void (^)(NSURLSessionAuthChallengeDisposition, NSURLCredential*))completionHandler
{
    [self handleChallenge:challenge completionHandler:completionHandler];
}
- (void)URLSession:(NSURLSession*)session task:(NSURLSessionTask*)task didReceiveChallenge:(NSURLAuthenticationChallenge*)challenge completionHandler:(void (^)(NSURLSessionAuthChallengeDisposition, NSURLCredential*))completionHandler
{
    [self handleChallenge:challenge completionHandler:completionHandler];
}
- (void)handleChallenge:(NSURLAuthenticationChallenge*)challenge completionHandler:(void (^)(NSURLSessionAuthChallengeDisposition, NSURLCredential*))completionHandler
{
    if (![challenge.protectionSpace.authenticationMethod isEqualToString:NSURLAuthenticationMethodServerTrust]) {
        completionHandler(NSURLSessionAuthChallengePerformDefaultHandling, nil);
        return;
    }
    char error[512] = {0};
    SecTrustRef trust = challenge.protectionSpace.serverTrust;
    if (WindLegacyTrust_Evaluate(trust, challenge.protectionSpace.host.UTF8String, error, sizeof(error))) {
        completionHandler(NSURLSessionAuthChallengeUseCredential, [NSURLCredential credentialForTrust:trust]);
    } else {
        self.failure = [NSString stringWithUTF8String:error];
        self.failureCode = -1202;
        completionHandler(NSURLSessionAuthChallengeCancelAuthenticationChallenge, nil);
    }
}
- (void)URLSession:(NSURLSession*)session task:(NSURLSessionTask*)task willPerformHTTPRedirection:(NSHTTPURLResponse*)response newRequest:(NSURLRequest*)request completionHandler:(void (^)(NSURLRequest*))completionHandler
{
    if (!self.allowRedirect) {
        completionHandler(nil);
        return;
    }
    if ([task.currentRequest.URL.scheme.lowercaseString isEqualToString:@"https"] &&
        ![request.URL.scheme.lowercaseString isEqualToString:@"https"]) {
        self.failure = @"Refused an HTTPS redirect to an insecure URL.";
        self.failureCode = -1202;
        completionHandler(nil);
    } else {
        NSMutableURLRequest* redirected = [request mutableCopy];
        NSURL* previous = task.currentRequest.URL;
        NSNumber* previousPort = previous.port ?: @([previous.scheme.lowercaseString isEqualToString:@"https"] ? 443 : 80);
        NSNumber* nextPort = request.URL.port ?: @([request.URL.scheme.lowercaseString isEqualToString:@"https"] ? 443 : 80);
        if (![previous.host.lowercaseString isEqualToString:request.URL.host.lowercaseString] ||
            ![previous.scheme.lowercaseString isEqualToString:request.URL.scheme.lowercaseString] ||
            ![previousPort isEqualToNumber:nextPort]) {
            [redirected setValue:nil forHTTPHeaderField:@"Authorization"];
            [redirected setValue:nil forHTTPHeaderField:@"Cookie"];
        }
        completionHandler(redirected);
    }
}
- (void)URLSession:(NSURLSession*)session dataTask:(NSURLSessionDataTask*)task didReceiveResponse:(NSURLResponse*)response completionHandler:(void (^)(NSURLSessionResponseDisposition))completionHandler
{
    if (![response isKindOfClass:[NSHTTPURLResponse class]] || response.expectedContentLength > (int64_t)MaximumResponseBytes) {
        self.failure = @"The HTTP response is invalid or exceeds the 16 MiB limit.";
        self.failureCode = -1103;
        completionHandler(NSURLSessionResponseCancel);
        return;
    }
    self.response = (NSHTTPURLResponse*)response;
    completionHandler(NSURLSessionResponseAllow);
}
- (void)URLSession:(NSURLSession*)session dataTask:(NSURLSessionDataTask*)task didReceiveData:(NSData*)data
{
    if (data.length > MaximumResponseBytes - self.data.length) {
        self.failure = @"The HTTP response exceeds the 16 MiB limit.";
        self.failureCode = -1103;
        [task cancel];
        return;
    }
    [self.data appendData:data];
}
- (void)URLSession:(NSURLSession*)session task:(NSURLSessionTask*)task didCompleteWithError:(NSError*)error
{
    NSMutableDictionary* headers = [NSMutableDictionary dictionary];
    for (id key in self.response.allHeaderFields) {
        NSString* name = [key description];
        // NSURLSession transparently decompresses supported content encodings.
        if ([name caseInsensitiveCompare:@"Content-Length"] == NSOrderedSame ||
            [name caseInsensitiveCompare:@"Content-Encoding"] == NSOrderedSame) { continue; }
        headers[name] = [self.response.allHeaderFields[key] description];
    }
    NSData* json = [NSJSONSerialization dataWithJSONObject:headers options:0 error:NULL];
    NSString* headerText = [[NSString alloc] initWithData:json encoding:NSUTF8StringEncoding];
    NSString* failure = self.failure ?: (error ? [NSString stringWithFormat:@"%@: %ld %@", error.domain, (long)error.code, error.localizedDescription] : nil);
    @synchronized ([LegacyHttpRequest class]) { [requests removeObjectForKey:@(self.request)]; }
    if (self.completion) {
        self.completion(self.request, (int)self.response.statusCode, self.data.bytes, (int)self.data.length,
                        headerText.UTF8String, failure.UTF8String, self.failureCode ?: (int)error.code);
    }
    [self.session finishTasksAndInvalidate];
    self.task = nil;
    self.session = nil;
}
@end

void WindLegacyHttp_Start(int identifier, const char* url, const char* method, const char* headers, const void* body, int bodyLength, int allowRedirect, LegacyHttpCompletion completion)
{
    @autoreleasepool {
        @try {
            NSURL* address = [NSURL URLWithString:[NSString stringWithUTF8String:url]];
            NSMutableURLRequest* request = [NSMutableURLRequest requestWithURL:address];
            request.HTTPMethod = [NSString stringWithUTF8String:method];
            if (bodyLength != 0) { request.HTTPBody = [NSData dataWithBytes:body length:bodyLength]; }
            NSData* headerData = [[NSString stringWithUTF8String:headers] dataUsingEncoding:NSUTF8StringEncoding];
            NSDictionary* values = [NSJSONSerialization JSONObjectWithData:headerData options:0 error:NULL];
            for (NSString* name in values) { [request setValue:values[name] forHTTPHeaderField:name]; }
            [request setValue:@"gzip, deflate" forHTTPHeaderField:@"Accept-Encoding"];
            LegacyHttpRequest* operation = [[LegacyHttpRequest alloc] init];
            operation.request = identifier;
            operation.allowRedirect = allowRedirect != 0;
            operation.completion = completion;
            operation.data = [NSMutableData data];
            NSURLSessionConfiguration* configuration = [NSURLSessionConfiguration ephemeralSessionConfiguration];
            configuration.TLSMinimumSupportedProtocol = kTLSProtocol12;
            configuration.HTTPShouldSetCookies = NO;
            configuration.HTTPCookieStorage = nil;
            configuration.URLCache = nil;
            configuration.timeoutIntervalForResource = 100;
            operation.session = [NSURLSession sessionWithConfiguration:configuration delegate:operation delegateQueue:nil];
            operation.task = [operation.session dataTaskWithRequest:request];
            @synchronized ([LegacyHttpRequest class]) {
                if (!requests) { requests = [NSMutableDictionary dictionary]; }
                requests[@(identifier)] = operation;
            }
            [operation.task resume];
        } @catch (NSException* exception) {
            if (completion) { completion(identifier, 0, NULL, 0, "{}", exception.reason.UTF8String, -1); }
        }
    }
}
void WindLegacyHttp_Cancel(int identifier)
{
    @synchronized ([LegacyHttpRequest class]) { [((LegacyHttpRequest*)requests[@(identifier)]).task cancel]; }
}
