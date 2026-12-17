#import <AVFoundation/AVFoundation.h>
#import <AudioToolbox/AudioToolbox.h>
#import <MetalKit/MetalKit.h>
#import <UIKit/UIKit.h>
#import <UserNotifications/UserNotifications.h>

extern void WindVisionPrepareNotifications(void);
extern void WindVisionActivate(UNNotificationResponse *response);

typedef struct
{
    double timestamp;
    int width, height;
    float left, top, right, bottom;
} WindFrame;

typedef struct
{
    void *context;
    int (*frame)(void *, const void *, const WindFrame *);
    void (*active)(void *, int);
    void (*disconnect)(void *);
    void (*pump)(void *);
    void (*touch)(void *, int, uintptr_t, float, float);
    void (*text)(void *, const char *, int, int, int, int);
    int (*should_change_text)(void *, const char *, int, int, const char *, int);
    void (*audio)(void *, float *, int);
} WindCallbacks;

static WindCallbacks callbacks;
static int frameRate;
static AudioQueueRef output;
static const int frames = 1024;

static void Mix(void *context, AudioQueueRef queue, AudioQueueBufferRef buffer)
{
    callbacks.audio(context, buffer->mAudioData, frames);
    buffer->mAudioDataByteSize = frames * 2 * sizeof(float);
    AudioQueueEnqueueBuffer(queue, buffer, 0, NULL);
}

static void StopAudio(void)
{
    if (!output)
        return;
    AudioQueueStop(output, true);
    AudioQueueDispose(output, true);
    output = NULL;
}

static BOOL recording;

static BOOL ConfigureSession(BOOL capture, NSError **error)
{
    AVAudioSession *session = AVAudioSession.sharedInstance;
    AVAudioSessionCategory category = capture ? AVAudioSessionCategoryPlayAndRecord : AVAudioSessionCategoryAmbient;
    return [session setCategory:category error:error] && [session setActive:YES error:error];
}

void WindLegacy_RequestRecording(void *context, void (*complete)(void *, int))
{
    if (![[NSBundle.mainBundle objectForInfoDictionaryKey:@"NSMicrophoneUsageDescription"] length])
    {
        complete(context, -1);
        return;
    }
    [AVAudioApplication requestRecordPermissionWithCompletionHandler:^(BOOL granted) {
      complete(context, granted ? 1 : 0);
    }];
}

int WindLegacy_SetRecording(int enabled)
{
    AVAudioSession *session = AVAudioSession.sharedInstance;
    @synchronized(session)
    {
        if (!ConfigureSession(enabled != 0, NULL))
        {
            ConfigureSession(recording, NULL);
            return 0;
        }
        recording = enabled != 0;
        return 1;
    }
}

static void StartAudio(void)
{
    if (!callbacks.audio || output)
        return;
    @synchronized(AVAudioSession.sharedInstance)
    {
        NSError *error = nil;
        if (!ConfigureSession(recording, &error))
        {
            NSLog(@"WindEngine audio session: %@", error);
            return;
        }
    }

    AudioStreamBasicDescription format = {
        44100, kAudioFormatLinearPCM, kAudioFormatFlagIsFloat | kAudioFormatFlagIsPacked, 8, 1, 8, 2, 32, 0};
    OSStatus status = AudioQueueNewOutput(&format, Mix, callbacks.context, NULL, NULL, 0, &output);
    for (int i = 0; !status && i < 3; i++)
    {
        AudioQueueBufferRef buffer;
        status = AudioQueueAllocateBuffer(output, frames * 2 * sizeof(float), &buffer);
        if (!status)
            Mix(callbacks.context, output, buffer);
    }
    if (!status)
        status = AudioQueueStart(output, NULL);
    if (status)
    {
        NSLog(@"WindEngine audio queue: %d", (int)status);
        StopAudio();
    }
}

@interface WindView : MTKView
@end

@implementation WindView
- (BOOL)canBecomeFirstResponder
{
    return YES;
}

- (void)sendTouches:(NSSet<UITouch *> *)touches phase:(int)phase
{
    CGSize size = self.bounds.size;
    if (self.paused || size.width <= 0 || size.height <= 0)
        return;
    for (UITouch *touch in touches)
    {
        CGPoint point = [touch locationInView:self];
        callbacks.touch(callbacks.context, phase, (uintptr_t)(__bridge void *)touch,
                        point.x * self.drawableSize.width / size.width,
                        point.y * self.drawableSize.height / size.height);
    }
}

- (void)touchesBegan:(NSSet<UITouch *> *)touches withEvent:(UIEvent *)event
{
    [self sendTouches:touches phase:0];
}
- (void)touchesMoved:(NSSet<UITouch *> *)touches withEvent:(UIEvent *)event
{
    [self sendTouches:touches phase:1];
}
- (void)touchesEnded:(NSSet<UITouch *> *)touches withEvent:(UIEvent *)event
{
    [self sendTouches:touches phase:2];
}
- (void)touchesCancelled:(NSSet<UITouch *> *)touches withEvent:(UIEvent *)event
{
    [self sendTouches:touches phase:3];
}
@end

@interface WindScene : UIResponder <UIWindowSceneDelegate, MTKViewDelegate, UITextViewDelegate>
@property(nonatomic, strong) UIWindow *window;
@property(nonatomic, strong) WindView *gameView;
@property(nonatomic, strong) UITextView *editor;
@property(nonatomic) BOOL changingText;
@property(nonatomic) BOOL initialized;
@property(nonatomic) BOOL interrupted;
@end

// Only the scene delegate owns the window. UIApplication may reconnect a discarded scene.
static __weak WindScene *host;

extern void WindVisionCancelPicker(void);
UIView *WindVisionGameView(void)
{
    return host.gameView;
}

@implementation WindScene
- (void)scene:(UIScene *)scene
    willConnectToSession:(UISceneSession *)session
                 options:(UISceneConnectionOptions *)options
{
    host = self;
    WindVisionActivate(options.notificationResponse);
    self.window = [[UIWindow alloc] initWithWindowScene:(UIWindowScene *)scene];
    UIViewController *controller = [UIViewController new];
    id<MTLDevice> device = MTLCreateSystemDefaultDevice();
    if (!device)
    {
        NSLog(@"WindEngine: Metal unavailable");
        return;
    }
    WindView *view = [[WindView alloc] initWithFrame:self.window.bounds device:device];
    view.colorPixelFormat = MTLPixelFormatBGRA8Unorm;
    view.autoResizeDrawable = YES;
    view.paused = YES;
    view.preferredFramesPerSecond = frameRate;
    view.multipleTouchEnabled = YES;
    view.delegate = self;
    self.gameView = view;
    controller.view = view;
    self.editor = [UITextView new];
    self.editor.alpha = 0.01;
    self.editor.delegate = self;
    self.editor.accessibilityElementsHidden = YES;
    [view addSubview:self.editor];
    self.window.rootViewController = controller;
    [self.window makeKeyAndVisible];
    [view becomeFirstResponder];
    [NSNotificationCenter.defaultCenter addObserver:self
                                           selector:@selector(audioInterrupted:)
                                               name:AVAudioSessionInterruptionNotification
                                             object:nil];
}

- (void)audioInterrupted:(NSNotification *)notification
{
    dispatch_async(dispatch_get_main_queue(), ^{
      self.interrupted = [notification.userInfo[AVAudioSessionInterruptionTypeKey] integerValue] ==
                         AVAudioSessionInterruptionTypeBegan;
      if (self.interrupted)
          StopAudio();
      else if (self.initialized && !self.gameView.paused)
          StartAudio();
    });
}

- (void)drawInMTKView:(MTKView *)view
{
    CGSize bounds = view.bounds.size;
    CGSize size = view.drawableSize;
    if (view.paused || bounds.width <= 0 || bounds.height <= 0 || size.width < 1 || size.height < 1)
        return;
    UIEdgeInsets insets = view.safeAreaInsets;
    CGFloat sx = size.width / bounds.width;
    CGFloat sy = size.height / bounds.height;
    WindFrame frame = {CACurrentMediaTime(), (int)size.width,   (int)size.height,  insets.left * sx,
                       insets.top * sy,      insets.right * sx, insets.bottom * sy};
    BOOL first = !self.initialized;
    self.initialized = YES;
    if (!callbacks.frame(callbacks.context, first ? CFBridgingRetain(view) : NULL, &frame))
    {
        view.paused = YES;
        StopAudio();
        [UIApplication.sharedApplication requestSceneSessionDestruction:self.window.windowScene.session
                                                                options:nil
                                                           errorHandler:nil];
        return;
    }
    if (first)
    {
        NSLog(@"WindEngine visionOS first frame %dx%d", frame.width, frame.height);
        if (!self.interrupted)
            StartAudio();
    }
}

- (void)mtkView:(MTKView *)view drawableSizeWillChange:(CGSize)size
{
    // Sample the size and safe area together on the next frame.
}

- (void)sceneDidBecomeActive:(UIScene *)scene
{
    self.gameView.paused = NO;
    if (self.initialized)
    {
        callbacks.active(callbacks.context, 1);
        if (!self.interrupted)
            StartAudio();
    }
}

- (void)sceneWillResignActive:(UIScene *)scene
{
    self.gameView.paused = YES;
    StopAudio();
    if (self.initialized)
        callbacks.active(callbacks.context, 0);
}

- (void)sceneDidDisconnect:(UIScene *)scene
{
    [NSNotificationCenter.defaultCenter removeObserver:self];
    WindVisionCancelPicker();
    self.gameView.paused = YES;
    self.gameView.delegate = nil;
    StopAudio();
    if (self.initialized)
        callbacks.disconnect(callbacks.context);
    self.initialized = NO;
    self.editor.delegate = nil;
    self.editor = nil;
    self.gameView = nil;
    self.window = nil;
    host = nil;
}

- (void)textViewDidChange:(UITextView *)view
{
    if (self.changingText)
    {
        return;
    }
    NSRange range = view.selectedRange;
    UITextRange *marked = view.markedTextRange;
    int markedStart = marked ? (int)[view offsetFromPosition:view.beginningOfDocument toPosition:marked.start] : -1;
    int markedLength = marked ? (int)[view offsetFromPosition:marked.start toPosition:marked.end] : 0;
    callbacks.text(callbacks.context, [view.text UTF8String], (int)range.location, (int)range.length, markedStart,
                   markedLength);
}
- (void)textViewDidChangeSelection:(UITextView *)view
{
    [self textViewDidChange:view];
}
- (BOOL)textView:(UITextView *)view shouldChangeTextInRange:(NSRange)range replacementText:(NSString *)text
{
    if (self.changingText)
        return YES;
    UITextRange *marked = view.markedTextRange;
    int result = callbacks.should_change_text(callbacks.context, view.text.UTF8String, (int)range.location,
                                              (int)range.length, text.UTF8String, marked && !marked.isEmpty);
    if (result == 2)
    {
        [view unmarkText];
        [self textViewDidChange:view];
    }
    return result == 1;
}
@end

// The workload runs UIApplication.Main and selects WindScene from Info.plist.
void WindVisionConfigure(const WindCallbacks *value, int fps)
{
    callbacks = *value;
    frameRate = fps;
    @autoreleasepool
    {
        WindVisionPrepareNotifications();
    }
}

// Only the standalone publisher needs its own application delegate.
@interface WindDelegate : UIResponder <UIApplicationDelegate>
@end

@implementation WindDelegate
- (BOOL)application:(UIApplication *)application didFinishLaunchingWithOptions:(NSDictionary *)options
{
    WindVisionPrepareNotifications();
    return YES;
}

- (UISceneConfiguration *)application:(UIApplication *)application
    configurationForConnectingSceneSession:(UISceneSession *)session
                                   options:(UISceneConnectionOptions *)options
{
    UISceneConfiguration *configuration = [[UISceneConfiguration alloc] initWithName:@"WindEngine"
                                                                         sessionRole:session.role];
    configuration.delegateClass = WindScene.class;
    return configuration;
}
@end

int WindVisionRun(const WindCallbacks *value, int fps)
{
    callbacks = *value;
    frameRate = fps;
    @autoreleasepool
    {
        char *argv[] = {(char *)NSBundle.mainBundle.executablePath.fileSystemRepresentation, NULL};
        return UIApplicationMain(1, argv, nil, NSStringFromClass(WindDelegate.class));
    }
}

void WindVisionWake(void)
{
    dispatch_async(dispatch_get_main_queue(), ^{
      if (host.initialized)
          callbacks.pump(callbacks.context);
    });
}

void WindVisionStop(void)
{
    host.gameView.paused = YES;
    host.gameView.delegate = nil;
    host.initialized = NO;
    StopAudio();
}

void *WindVisionWindow(void)
{
    return (__bridge void *)host.window;
}
const char *WindVisionHome(void)
{
    return NSHomeDirectory().fileSystemRepresentation;
}
const char *WindVisionBundle(void)
{
    return NSBundle.mainBundle.resourcePath.fileSystemRepresentation;
}
const char *WindVisionLanguage(void)
{
    return NSLocale.preferredLanguages.firstObject.UTF8String;
}

int WindVisionExcludeBackup(const char *directory)
{
    NSURL *url = [NSURL fileURLWithPath:@(directory) isDirectory:YES];
    return [url setResourceValue:@YES forKey:NSURLIsExcludedFromBackupKey error:nil];
}

// Text editing shares the Apple UTF-16/IME adapter. The floating keyboard does not resize the window.
int WindLegacy_KeyboardHeight(void)
{
    return 0;
}
char *WindLegacy_CopyClipboardText(void)
{
    return strdup(UIPasteboard.generalPasteboard.string.UTF8String ?: "");
}
void WindLegacy_FreeClipboardText(char *text)
{
    free(text);
}
void WindLegacy_SetClipboardText(const char *text)
{
    UIPasteboard.generalPasteboard.string = @(text);
}

void WindLegacy_SetText(const char *text, int start, int length, int multiline, int secure, int cancelMarkedText, int x,
                        int y, int width, int height)
{
    UITextView *editor = host.editor;
    if (!editor)
        return;
    CGRect bounds = host.gameView.bounds;
    CGFloat scaleX = host.gameView.drawableSize.width > 0 && bounds.size.width > 0
                         ? host.gameView.drawableSize.width / bounds.size.width
                         : host.gameView.contentScaleFactor;
    CGFloat scaleY = host.gameView.drawableSize.height > 0 && bounds.size.height > 0
                         ? host.gameView.drawableSize.height / bounds.size.height
                         : host.gameView.contentScaleFactor;
    CGRect frame = CGRectMake(x / scaleX, y / scaleY, MAX(1, width / scaleX), MAX(1, height / scaleY));
    host.changingText = YES;
    if (!CGRectEqualToRect(editor.frame, frame))
        editor.frame = frame;
    UITextRange *marked = editor.markedTextRange;
    BOOL hasMarkedText = marked && !marked.isEmpty;
    if (!hasMarkedText || cancelMarkedText)
    {
        UIReturnKeyType returnKey = multiline ? UIReturnKeyDefault : UIReturnKeyDone;
        BOOL returnKeyChanged = editor.returnKeyType != returnKey;
        BOOL secureChanged = editor.secureTextEntry != (secure != 0);
        if (hasMarkedText)
            [editor unmarkText];
        if (returnKeyChanged)
            editor.returnKeyType = returnKey;
        if (secureChanged)
            editor.secureTextEntry = secure != 0;
        NSString *value = [NSString stringWithUTF8String:text];
        if (hasMarkedText || secureChanged || ![editor.text isEqualToString:value])
            editor.text = value;
        NSRange selection = NSMakeRange(start, length);
        if (!NSEqualRanges(editor.selectedRange, selection))
            editor.selectedRange = selection;
        if ((returnKeyChanged || secureChanged) && editor.isFirstResponder)
            [editor reloadInputViews];
    }
    host.changingText = NO;
}

void WindLegacy_SetTextFocus(int enabled)
{
    if (enabled)
    {
        if (!host.editor.isFirstResponder)
            [host.editor becomeFirstResponder];
    }
    else if (host.editor.isFirstResponder)
    {
        [host.editor resignFirstResponder];
        [host.gameView becomeFirstResponder];
    }
}
