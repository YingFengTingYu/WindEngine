#import <AVFoundation/AVFoundation.h>
#import <dispatch/dispatch.h>
#include <stdint.h>
#include <math.h>

// These selectors arrived in iOS 9. Runtime selector checks keep the iOS 7
// path independent of newer SDK availability helpers and voice metadata.
@protocol LegacyVoiceMetadata <NSObject>
@property(nonatomic, readonly) NSString *identifier;
@property(nonatomic, readonly) NSString *name;
@property(nonatomic, readonly) NSInteger quality;
@end

static NSString *VoiceIdentifier(AVSpeechSynthesisVoice *voice)
{
    if ([voice respondsToSelector:@selector(identifier)]) {
        return [(id<LegacyVoiceMetadata>)voice identifier];
    }
    return [@"language:" stringByAppendingString:voice.language];
}

void WindLegacy_SpeechDispatch(void (*callback)(void *), void *context)
{
    dispatch_async(dispatch_get_main_queue(), ^{ callback(context); });
}

int32_t WindLegacy_SpeechEnumerate(void *context,
    int32_t (*add)(void *, const char *, const char *, const char *, int32_t))
{
    @autoreleasepool {
        @try {
            for (AVSpeechSynthesisVoice *voice in [AVSpeechSynthesisVoice speechVoices]) {
                NSString *name = [[NSLocale currentLocale] displayNameForKey:NSLocaleIdentifier value:voice.language] ?: voice.language;
                int32_t quality = 0;
                if ([voice respondsToSelector:@selector(name)]) { name = [(id<LegacyVoiceMetadata>)voice name]; }
                if ([voice respondsToSelector:@selector(quality)]) { quality = (int32_t)[(id<LegacyVoiceMetadata>)voice quality]; }
                if (!add(context, VoiceIdentifier(voice).UTF8String, name.UTF8String, voice.language.UTF8String, quality)) { return 0; }
            }
            return 1;
        } @catch (NSException *exception) { return 0; }
    }
}

@interface LegacySpeechSession : NSObject<AVSpeechSynthesizerDelegate>
@property(nonatomic, strong) AVSpeechSynthesizer *synthesizer;
@property(nonatomic, strong) AVSpeechUtterance *activeUtterance;
@property(nonatomic) int64_t request;
@property(nonatomic) int64_t completed;
- (void)stop;
@end

@implementation LegacySpeechSession
- (void)stop
{
    // Invalidate first: stop can deliver a cancellation callback synchronously.
    self.activeUtterance = nil;
    self.request = 0;
    [self.synthesizer stopSpeakingAtBoundary:AVSpeechBoundaryImmediate];
}
- (void)speechSynthesizer:(AVSpeechSynthesizer *)synthesizer didFinishSpeechUtterance:(AVSpeechUtterance *)utterance
{
    if (utterance != self.activeUtterance) { return; }
    self.completed = self.request;
    self.activeUtterance = nil;
    self.request = 0;
}
- (void)speechSynthesizer:(AVSpeechSynthesizer *)synthesizer didCancelSpeechUtterance:(AVSpeechUtterance *)utterance
{
    [self speechSynthesizer:synthesizer didFinishSpeechUtterance:utterance];
}
@end

// All session operations, including polling completion and releasing the
// synthesizer, run on the main queue. No managed object is retained by delegates.
void *WindLegacy_SpeechCreate(void)
{
    @autoreleasepool {
        @try {
            LegacySpeechSession *session = [LegacySpeechSession new];
            session.synthesizer = [AVSpeechSynthesizer new];
            if (!session.synthesizer) { return NULL; }
            session.synthesizer.delegate = session;
            return (__bridge_retained void *)session;
        } @catch (NSException *exception) { return NULL; }
    }
}

int32_t WindLegacy_SpeechSpeak(void *handle, const char *text, const char *language,
    const char *identifier, int32_t volume, int32_t rate, int64_t request)
{
    @autoreleasepool {
        @try {
            LegacySpeechSession *session = (__bridge LegacySpeechSession *)handle;
            if (!session) { return 0; }
            AVSpeechUtterance *utterance = [[AVSpeechUtterance alloc] initWithString:[NSString stringWithUTF8String:text]];
            NSString *selected = [NSString stringWithUTF8String:identifier];
            AVSpeechSynthesisVoice *choice = nil;
            if (selected.length) {
                for (AVSpeechSynthesisVoice *voice in [AVSpeechSynthesisVoice speechVoices]) {
                    if ([VoiceIdentifier(voice) isEqualToString:selected]) { choice = voice; break; }
                }
            }
            utterance.voice = choice ?: [AVSpeechSynthesisVoice voiceWithLanguage:[NSString stringWithUTF8String:language]];
            utterance.volume = fmaxf(0, fminf(1, volume / 100.0f));
            utterance.rate = fmaxf(AVSpeechUtteranceMinimumSpeechRate,
                fminf(AVSpeechUtteranceMaximumSpeechRate, AVSpeechUtteranceDefaultSpeechRate * powf(2, rate / 10.0f)));
            session.activeUtterance = utterance;
            session.request = request;
            [session.synthesizer speakUtterance:utterance];
            return 1;
        } @catch (NSException *exception) { return 0; }
    }
}

int64_t WindLegacy_SpeechCompleted(void *handle)
{
    return [(__bridge LegacySpeechSession *)handle completed];
}

void WindLegacy_SpeechStop(void *handle)
{
    @autoreleasepool {
        @try { [(__bridge LegacySpeechSession *)handle stop]; }
        @catch (NSException *exception) { }
    }
}

void WindLegacy_SpeechDispose(void *handle)
{
    @autoreleasepool {
        LegacySpeechSession *session = (__bridge_transfer LegacySpeechSession *)handle;
        session.synthesizer.delegate = nil;
        @try { [session stop]; }
        @catch (NSException *exception) { }
    }
}
