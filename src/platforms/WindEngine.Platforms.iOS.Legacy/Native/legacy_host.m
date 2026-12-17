#import <UIKit/UIKit.h>
#import <GLKit/GLKit.h>
#import <OpenGLES/ES2/gl.h>
#import <AVFoundation/AVFoundation.h>
#import <AudioToolbox/AudioToolbox.h>
#import <QuartzCore/QuartzCore.h>
#import <CoreMotion/CoreMotion.h>
#include <math.h>
#include <stdint.h>
#include <stdlib.h>
#include <string.h>

typedef struct
{
    void *user_data;
    void (*ready)(void *, int, int);
    void (*frame)(void *, double, int, int, unsigned int);
    void (*active)(void *, int);
    void (*touch)(void *, int, uintptr_t, float, float);
    void (*text)(void *, const char *, int, int, int, int);
    void (*audio)(void *, float *, int);
    void (*pump)(void *);
    int (*should_change_text)(void *, const char *, int, int, const char *, int);
} LegacyCallbacks;
static LegacyCallbacks callbacks;
static AudioQueueRef audioQueue;
static AudioQueueBufferRef audioBuffers[3];
static const int audioFrames = 1024;
static int keyboardHeight;

@interface LegacyView : UIView
@property(nonatomic, retain) GLKView *glView;
@property(nonatomic, readonly) NSInteger drawableWidth;
@property(nonatomic, readonly) NSInteger drawableHeight;
- (void)bindDrawable;
- (void)display;
@end
@interface LegacyController : UIViewController
@end
@interface LegacyTextView : UITextView
@end
@implementation LegacyTextView
- (BOOL)pointInside:(CGPoint)point withEvent:(UIEvent *)event
{
    return NO; // The game owns pointer selection while UIKit owns keyboard input.
}
- (CGRect)caretRectForPosition:(UITextPosition *)position
{
    return self.bounds;
}
- (CGRect)firstRectForRange:(UITextRange *)range
{
    return self.bounds;
}
@end
@interface LegacyHost : UIResponder <UIApplicationDelegate, GLKViewDelegate, UITextViewDelegate>
@property(nonatomic, retain) UIWindow *window;
@property(nonatomic, retain) LegacyView *gameView;
@property(nonatomic, retain) EAGLContext *context;
@property(nonatomic, retain) CADisplayLink *link;
@property(nonatomic, retain) UITextView *editor;
@property(nonatomic, retain) UILabel *errorLabel;
@property(nonatomic) BOOL initialized;
@property(nonatomic) BOOL changingText;
@property(nonatomic) double frameTime;
- (void)wake;
@end
static LegacyHost *host;
typedef int (*LegacyAccessibilityAction)(void *, int, int, double);
static LegacyAccessibilityAction accessibilityAction;
static void *accessibilityContext;
static NSMutableDictionary *accessibilityElementsById;

@interface LegacyAccessibilityElement : UIAccessibilityElement
@property(nonatomic, retain) NSDictionary *node;
@end

@implementation LegacyAccessibilityElement
- (void)dealloc
{
    [_node release];
    [super dealloc];
}
- (BOOL)performAction:(int)action value:(double)value
{
    return accessibilityAction && accessibilityAction(accessibilityContext, [[_node objectForKey:@"id"] intValue], action, value);
}
- (BOOL)accessibilityActivate
{
    int actions = [[_node objectForKey:@"actions"] intValue];
    return [self performAction:(actions & 4) ? 4 : (actions & 2) ? 2 : 1 value:0];
}
- (void)adjust:(int)direction
{
    NSNumber *number = [_node objectForKey:@"number"];
    if (!number) return;
    double lo = [[_node objectForKey:@"min"] doubleValue], hi = [[_node objectForKey:@"max"] doubleValue];
    double step = [[_node objectForKey:@"step"] doubleValue];
    [self performAction:8 value:fmax(lo, fmin(hi, number.doubleValue + direction * (step > 0 ? step : (hi - lo) / 10)))];
}
- (void)accessibilityIncrement { [self adjust:1]; }
- (void)accessibilityDecrement { [self adjust:-1]; }
- (void)accessibilityElementDidBecomeFocused
{
    if (!CGRectIntersectsRect(self.accessibilityFrame, UIAccessibilityConvertFrameToScreenCoordinates(host.gameView.bounds, host.gameView)))
        [self performAction:32 value:0];
}
@end

void WindLegacy_SetAccessibility(const uint8_t *bytes, int length, void *context, LegacyAccessibilityAction action)
{
    accessibilityAction = action;
    accessibilityContext = context;
    if (!bytes || length <= 0)
    {
        host.gameView.accessibilityElements = nil;
        [accessibilityElementsById release];
        accessibilityElementsById = nil;
        return;
    }
    NSArray *nodes = [NSJSONSerialization JSONObjectWithData:[NSData dataWithBytes:bytes length:(NSUInteger)length]
        options:0 error:NULL];
    if (![nodes isKindOfClass:[NSArray class]]) return;
    NSMutableArray *elements = [NSMutableArray arrayWithCapacity:nodes.count];
    NSMutableDictionary *next = [[NSMutableDictionary alloc] initWithCapacity:nodes.count];
    CGRect viewBounds = host.gameView.bounds;
    for (NSDictionary *node in nodes)
    {
        NSNumber *identifier = [node objectForKey:@"id"];
        LegacyAccessibilityElement *element = [accessibilityElementsById objectForKey:identifier];
        if (!element) element = [[[LegacyAccessibilityElement alloc] initWithAccessibilityContainer:host.gameView] autorelease];
        element.node = node;
        NSString *name = [node objectForKey:@"name"], *hint = [node objectForKey:@"hint"], *value = [node objectForKey:@"value"];
        element.accessibilityLabel = [name isKindOfClass:[NSString class]] ? name : nil;
        element.accessibilityHint = [hint isKindOfClass:[NSString class]] ? hint : nil;
        element.accessibilityValue = [value isKindOfClass:[NSString class]] ? value : nil;
        NSString *role = [node objectForKey:@"role"];
        UIAccessibilityTraits traits = UIAccessibilityTraitNone;
        if ([role isEqualToString:@"Button"] || [role isEqualToString:@"Toggle"]) traits = UIAccessibilityTraitButton;
        if ([role isEqualToString:@"Link"]) traits = UIAccessibilityTraitLink;
        if ([role isEqualToString:@"Text"]) traits = UIAccessibilityTraitStaticText;
        if ([role isEqualToString:@"Slider"]) traits = UIAccessibilityTraitAdjustable;
        if (![[node objectForKey:@"enabled"] boolValue]) traits |= UIAccessibilityTraitNotEnabled;
        if ([[node objectForKey:@"checked"] boolValue]) traits |= UIAccessibilityTraitSelected;
        element.accessibilityTraits = traits;
        CGRect local = CGRectMake(viewBounds.origin.x + [[node objectForKey:@"x"] doubleValue] * viewBounds.size.width,
            viewBounds.origin.y + [[node objectForKey:@"y"] doubleValue] * viewBounds.size.height,
            [[node objectForKey:@"w"] doubleValue] * viewBounds.size.width,
            [[node objectForKey:@"h"] doubleValue] * viewBounds.size.height);
        element.accessibilityFrame = UIAccessibilityConvertFrameToScreenCoordinates(local, host.gameView);
        [elements addObject:element];
        [next setObject:element forKey:identifier];
    }
    BOOL changed = ![host.gameView.accessibilityElements isEqualToArray:elements];
    host.gameView.isAccessibilityElement = NO;
    host.gameView.accessibilityElements = elements;
    [accessibilityElementsById release];
    accessibilityElementsById = next;
    if (changed && UIAccessibilityIsVoiceOverRunning()) UIAccessibilityPostNotification(UIAccessibilityLayoutChangedNotification, nil);
}
static NSString *windNotificationTap;
static void (*windPermissionReply)(int);
static void windTakeNote(UILocalNotification *note)
{
    NSString *value = [note.userInfo objectForKey:@"windPayload"];
    if (value) { [windNotificationTap release]; windNotificationTap = [value copy]; }
}
static CMMotionManager *gravityManager;

int WindLegacy_IsApplicationActive(void)
{
    return [UIApplication sharedApplication].applicationState == UIApplicationStateActive;
}

void WindLegacy_SetGravityActive(int active)
{
    if (!active)
    {
        [gravityManager stopDeviceMotionUpdates];
        [gravityManager stopAccelerometerUpdates];
        [gravityManager release];
        gravityManager = nil;
        return;
    }
    if (gravityManager) return;

    gravityManager = [[CMMotionManager alloc] init];
    gravityManager.deviceMotionUpdateInterval = 1.0 / 60.0;
    gravityManager.accelerometerUpdateInterval = 1.0 / 60.0;
    if (gravityManager.deviceMotionAvailable)
        [gravityManager startDeviceMotionUpdatesUsingReferenceFrame:CMAttitudeReferenceFrameXArbitraryZVertical];
    else if (gravityManager.accelerometerAvailable)
        [gravityManager startAccelerometerUpdates];
}

int WindLegacy_ReadGravity(float *x, float *y, float *z, double *timestamp, int *fused, int *turns)
{
    CMAcceleration sample;
    if (gravityManager.deviceMotionActive)
    {
        CMDeviceMotion *motion = gravityManager.deviceMotion;
        if (!motion) return 0;
        sample = motion.gravity;
        *timestamp = motion.timestamp;
        *fused = 1;
    }
    else
    {
        CMAccelerometerData *reading = gravityManager.accelerometerData;
        if (!reading) return 0;
        sample = reading.acceleration;
        *timestamp = reading.timestamp;
        *fused = 0;
    }
    *x = sample.x;
    *y = sample.y;
    *z = sample.z;
    switch (host.window.rootViewController.interfaceOrientation)
    {
        case UIInterfaceOrientationLandscapeLeft: *turns = 1; break;
        case UIInterfaceOrientationPortraitUpsideDown: *turns = 2; break;
        case UIInterfaceOrientationLandscapeRight: *turns = 3; break;
        default: *turns = 0; break;
    }
    return 1;
}

@implementation LegacyView
- (NSInteger)drawableWidth
{
    return self.glView ? self.glView.drawableWidth : MAX(1, lround(self.bounds.size.width * self.contentScaleFactor));
}
- (NSInteger)drawableHeight
{
    return self.glView ? self.glView.drawableHeight : MAX(1, lround(self.bounds.size.height * self.contentScaleFactor));
}
- (void)bindDrawable
{
    [self.glView bindDrawable];
}
- (void)display
{
    [self.glView display];
}

- (void)dealloc
{
    self.glView = nil;
    [super dealloc];
}
- (BOOL)canBecomeFirstResponder
{
    return YES;
}
- (void)sendTouches:(NSSet *)touches phase:(int)phase
{
    CGFloat sx = self.bounds.size.width > 0 ? self.drawableWidth / self.bounds.size.width : self.contentScaleFactor;
    CGFloat sy = self.bounds.size.height > 0 ? self.drawableHeight / self.bounds.size.height : self.contentScaleFactor;
    for (UITouch *touch in touches)
    {
        CGPoint point = [touch locationInView:self];
        callbacks.touch(callbacks.user_data, phase, (uintptr_t)touch, point.x * sx, point.y * sy);
    }
}
- (void)touchesBegan:(NSSet *)touches withEvent:(UIEvent *)event
{
    [self sendTouches:touches phase:0];
}
- (void)touchesMoved:(NSSet *)touches withEvent:(UIEvent *)event
{
    [self sendTouches:touches phase:1];
}
- (void)touchesEnded:(NSSet *)touches withEvent:(UIEvent *)event
{
    [self sendTouches:touches phase:2];
}
- (void)touchesCancelled:(NSSet *)touches withEvent:(UIEvent *)event
{
    [self sendTouches:touches phase:3];
}
@end
@implementation LegacyController
- (BOOL)prefersStatusBarHidden
{
    return YES;
}
- (BOOL)shouldAutorotate
{
    return YES;
}
- (UIInterfaceOrientationMask)supportedInterfaceOrientations
{
    return UIInterfaceOrientationMaskLandscape;
}
@end
@implementation LegacyHost
- (BOOL)application:(UIApplication *)app didFinishLaunchingWithOptions:(NSDictionary *)options
{
    host = self;
    windTakeNote([options objectForKey:UIApplicationLaunchOptionsLocalNotificationKey]);
    self.gameView = [[[LegacyView alloc] initWithFrame:[[UIScreen mainScreen] bounds]] autorelease];
    self.context = [[[EAGLContext alloc] initWithAPI:kEAGLRenderingAPIOpenGLES2] autorelease];
    if (self.context && [EAGLContext setCurrentContext:self.context])
    {
        GLKView *glView = [[[GLKView alloc] initWithFrame:self.gameView.bounds context:self.context] autorelease];
        glView.drawableColorFormat = GLKViewDrawableColorFormatRGBA8888;
        const GLubyte *extensions = glGetString(GL_EXTENSIONS);
        NSString *extensionList = extensions ? [NSString stringWithUTF8String:(const char *)extensions] : @"";
        glView.drawableDepthFormat = [[extensionList componentsSeparatedByString:@" "] containsObject:@"GL_OES_depth24"]
            ? GLKViewDrawableDepthFormat24 : GLKViewDrawableDepthFormat16;
        glView.drawableStencilFormat = GLKViewDrawableStencilFormatNone;
        glView.drawableMultisample = GLKViewDrawableMultisampleNone;
        glView.enableSetNeedsDisplay = NO;
        glView.userInteractionEnabled = NO;
        glView.autoresizingMask = UIViewAutoresizingFlexibleWidth | UIViewAutoresizingFlexibleHeight;
        glView.contentScaleFactor = MIN([[UIScreen mainScreen] scale], 2);
        glView.delegate = self;
        self.gameView.glView = glView;
        [self.gameView addSubview:glView];
    }
    if (!self.gameView.glView) return NO;
    self.gameView.multipleTouchEnabled = YES;
    self.gameView.contentScaleFactor = MIN([[UIScreen mainScreen] scale], 2);
    LegacyController *controller = [[[LegacyController alloc] init] autorelease];
    controller.view = self.gameView;
    self.window = [[[UIWindow alloc] initWithFrame:[[UIScreen mainScreen] bounds]] autorelease];
    self.window.rootViewController = controller;
    [self.window makeKeyAndVisible];
    [self.gameView becomeFirstResponder];
    self.editor = [[[LegacyTextView alloc] initWithFrame:CGRectMake(0, 0, 1, 1)] autorelease];
    self.editor.alpha = 0.01;
    self.editor.delegate = self;
    self.editor.autocorrectionType = UITextAutocorrectionTypeNo;
    self.editor.returnKeyType = UIReturnKeyDone;
    self.editor.scrollEnabled = NO;
    [self.gameView addSubview:self.editor];
    [[NSNotificationCenter defaultCenter] addObserver:self
                                             selector:@selector(keyboardChanged:)
                                                 name:UIKeyboardWillChangeFrameNotification
                                               object:nil];
    [[NSNotificationCenter defaultCenter] addObserver:self
                                             selector:@selector(audioInterrupted:)
                                                 name:AVAudioSessionInterruptionNotification
                                               object:nil];
    self.link = [CADisplayLink displayLinkWithTarget:self selector:@selector(display:)];
    self.link.frameInterval = 1;
    self.link.paused = YES;
    [self.link addToRunLoop:[NSRunLoop mainRunLoop] forMode:NSRunLoopCommonModes];
    [self performSelector:@selector(initializeGame) withObject:nil afterDelay:0.1];
    return YES;
}
- (void)initializeGame
{
    [EAGLContext setCurrentContext:self.context];
    [self.gameView bindDrawable];
    callbacks.ready(callbacks.user_data, (int)self.gameView.drawableWidth, (int)self.gameView.drawableHeight);
    self.initialized = YES;
    self.link.paused = NO;
}
- (void)display:(CADisplayLink *)link
{
    self.frameTime = link.timestamp;
    [self.gameView display];
}
- (void)glkView:(GLKView *)view drawInRect:(CGRect)rect
{
    if (!self.initialized)
    {
        glClearColor(0, 0, 0, 1);
        glClear(GL_COLOR_BUFFER_BIT);
        return;
    }
    GLint framebuffer;
    glGetIntegerv(GL_FRAMEBUFFER_BINDING, &framebuffer);
    callbacks.frame(callbacks.user_data, self.frameTime, (int)view.drawableWidth, (int)view.drawableHeight,
                    (unsigned int)framebuffer);
}
- (void)wake
{
    if (self.initialized && callbacks.pump)
    {
        if ([UIApplication sharedApplication].applicationState == UIApplicationStateActive)
        {
            [EAGLContext setCurrentContext:self.context];
        }
        callbacks.pump(callbacks.user_data);
    }
}
- (void)applicationWillResignActive:(UIApplication *)app
{
    self.link.paused = YES;
    if (self.initialized)
    {
        callbacks.active(callbacks.user_data, 0);
    }
    [EAGLContext setCurrentContext:self.context];
    glFinish();
    [self.editor resignFirstResponder];
}
- (void)application:(UIApplication *)app didRegisterUserNotificationSettings:(UIUserNotificationSettings *)settings
{
    if (windPermissionReply) {
        void (*reply)(int) = windPermissionReply;
        windPermissionReply = NULL;
        reply((settings.types & UIUserNotificationTypeAlert) != 0);
    }
}
- (void)application:(UIApplication *)app didReceiveLocalNotification:(UILocalNotification *)note
{
    if (app.applicationState != UIApplicationStateActive) windTakeNote(note);
}
- (void)applicationDidBecomeActive:(UIApplication *)app
{
    if (self.initialized)
    {
        callbacks.active(callbacks.user_data, 1);
        self.link.paused = NO;
    }
}

- (void)keyboardChanged:(NSNotification *)notification
{
    CGRect screen = [[notification.userInfo objectForKey:UIKeyboardFrameEndUserInfoKey] CGRectValue];
    CGRect frame = [self.window convertRect:screen fromWindow:nil];
    CGRect local = [self.gameView convertRect:frame fromView:self.window];
    CGRect covered = CGRectIntersection(self.gameView.bounds, local);
    keyboardHeight = !CGRectIsEmpty(covered) && CGRectGetMaxY(covered) >= CGRectGetMaxY(self.gameView.bounds)
        ? (int)lround(CGRectGetHeight(covered) * self.gameView.contentScaleFactor) : 0;
}
- (void)audioInterrupted:(NSNotification *)notification
{
    NSUInteger kind = [[notification.userInfo objectForKey:AVAudioSessionInterruptionTypeKey] unsignedIntegerValue];
    if (audioQueue)
    {
        if (kind == AVAudioSessionInterruptionTypeBegan)
        {
            AudioQueuePause(audioQueue);
        }
        else if ([UIApplication sharedApplication].applicationState == UIApplicationStateActive)
        {
            [[AVAudioSession sharedInstance] setActive:YES error:NULL];
            AudioQueueStart(audioQueue, NULL);
        }
    }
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
    callbacks.text(callbacks.user_data, [view.text UTF8String], (int)range.location, (int)range.length, markedStart,
                   markedLength);
}
- (void)textViewDidChangeSelection:(UITextView *)view
{
    [self textViewDidChange:view];
}
- (BOOL)textView:(UITextView *)view shouldChangeTextInRange:(NSRange)range replacementText:(NSString *)text
{
    if (self.changingText) return YES;
    UITextRange *marked = view.markedTextRange;
    int result = callbacks.should_change_text(callbacks.user_data, view.text.UTF8String, (int)range.location,
                                              (int)range.length, text.UTF8String, marked && !marked.isEmpty);
    if (result == 2)
    {
        [view unmarkText];
        [self textViewDidChange:view];
    }
    return result == 1;
}
@end

int WindLegacy_Run(const LegacyCallbacks *value)
{
    callbacks = *value;
    @autoreleasepool
    {
        return UIApplicationMain(0, NULL, nil, @"LegacyHost");
    }
}
int WindLegacy_ExcludeBackup(const char *path)
{
    NSURL *url = [NSURL fileURLWithPath:[NSString stringWithUTF8String:path]];
    return [url setResourceValue:@YES forKey:NSURLIsExcludedFromBackupKey error:NULL] ? 1 : 0;
}
const char *WindLegacy_Home(void)
{
    return [NSHomeDirectory() UTF8String];
}
const char *WindLegacy_Bundle(void)
{
    return [[[NSBundle mainBundle] resourcePath] UTF8String];
}
void WindLegacy_RequestRecording(void *data, void (*complete)(void *, int))
{
    if (![[[NSBundle mainBundle] objectForInfoDictionaryKey:@"NSMicrophoneUsageDescription"] length]) {
        complete(data, -1);
        return;
    }
    [[AVAudioSession sharedInstance] requestRecordPermission:^(BOOL allowed) { complete(data, allowed ? 1 : 0); }];
}

int WindLegacy_SetRecording(int enabled)
{
    AVAudioSession *session = [AVAudioSession sharedInstance];
    if (![session setCategory:(enabled ? AVAudioSessionCategoryPlayAndRecord : AVAudioSessionCategoryPlayback)
              withOptions:AVAudioSessionCategoryOptionMixWithOthers error:nil]) return 0;
    if ([session setActive:YES error:nil]) return 1;
    if (enabled) [session setCategory:AVAudioSessionCategoryPlayback withOptions:AVAudioSessionCategoryOptionMixWithOthers error:nil];
    return 0;
}

const char *WindLegacy_Language(void)
{
    return [[[NSLocale preferredLanguages] firstObject] UTF8String];
}
int WindLegacy_IsPad(void)
{
    return [UIDevice currentDevice].userInterfaceIdiom == UIUserInterfaceIdiomPad;
}
uint64_t WindLegacy_PhysicalMemory(void)
{
    return [[NSProcessInfo processInfo] physicalMemory];
}
void WindLegacy_SetGamepadIdleTimerDisabled(int disabled)
{
    [UIApplication sharedApplication].idleTimerDisabled = disabled != 0;
}
int WindLegacy_IsLandscapeRight(void)
{
    return host.window.rootViewController.interfaceOrientation == UIInterfaceOrientationLandscapeRight;
}
int WindLegacy_IsMainThread(void)
{
    return [NSThread isMainThread];
}
void WindLegacy_WakeMain(void)
{
    [host performSelectorOnMainThread:@selector(wake) withObject:nil waitUntilDone:NO];
}
void WindLegacy_ShowError(const char *message)
{
    NSString *text = [NSString stringWithUTF8String:message];
    dispatch_async(dispatch_get_main_queue(), ^{
      host.link.paused = YES;
      if (!host.errorLabel)
      {
          host.errorLabel = [[[UILabel alloc] initWithFrame:host.gameView.bounds] autorelease];
          host.errorLabel.autoresizingMask = UIViewAutoresizingFlexibleWidth | UIViewAutoresizingFlexibleHeight;
          host.errorLabel.numberOfLines = 0;
          host.errorLabel.font = [UIFont systemFontOfSize:13];
          host.errorLabel.backgroundColor = [UIColor blackColor];
          host.errorLabel.textColor = [UIColor whiteColor];
          [host.gameView addSubview:host.errorLabel];
      }
      host.errorLabel.text = text;
      NSLog(@"Legacy iOS failure: %@", text);
    });
}
void WindLegacy_SetText(const char *text, int start, int length, int multiline, int secure, int cancelMarkedText,
                        int x, int y, int width, int height)
{
    UITextView *editor = host.editor;
    if (!editor) return;
    CGRect bounds = host.gameView.bounds;
    CGFloat scaleX = host.gameView.drawableWidth > 0 && bounds.size.width > 0
        ? host.gameView.drawableWidth / bounds.size.width : host.gameView.contentScaleFactor;
    CGFloat scaleY = host.gameView.drawableHeight > 0 && bounds.size.height > 0
        ? host.gameView.drawableHeight / bounds.size.height : host.gameView.contentScaleFactor;
    CGRect frame = CGRectMake(x / scaleX, y / scaleY, MAX(1, width / scaleX), MAX(1, height / scaleY));
    host.changingText = YES;
    if (!CGRectEqualToRect(editor.frame, frame)) editor.frame = frame;
    UITextRange *marked = editor.markedTextRange;
    BOOL hasMarkedText = marked && !marked.isEmpty;
    if (!hasMarkedText || cancelMarkedText)
    {
        UIReturnKeyType returnKey = multiline ? UIReturnKeyDefault : UIReturnKeyDone;
        BOOL returnKeyChanged = editor.returnKeyType != returnKey;
        BOOL secureChanged = editor.secureTextEntry != (secure != 0);
        if (hasMarkedText) [editor unmarkText];
        if (returnKeyChanged) editor.returnKeyType = returnKey;
        if (secureChanged) editor.secureTextEntry = secure != 0;
        NSString *value = [NSString stringWithUTF8String:text];
        if (hasMarkedText || secureChanged || ![editor.text isEqualToString:value]) editor.text = value;
        NSRange selection = NSMakeRange(start, length);
        if (!NSEqualRanges(editor.selectedRange, selection)) editor.selectedRange = selection;
        if ((returnKeyChanged || secureChanged) && editor.isFirstResponder) [editor reloadInputViews];
    }
    host.changingText = NO;
}

void WindLegacy_SetTextFocus(int enabled)
{
    if (enabled)
    {
        if (!host.editor.isFirstResponder) [host.editor becomeFirstResponder];
    }
    else if (host.editor.isFirstResponder)
    {
        [host.editor resignFirstResponder];
        [host.gameView becomeFirstResponder];
    }
}
const char *WindLegacy_TakeNotification(void)
{
    NSString *value = [windNotificationTap autorelease];
    windNotificationTap = nil;
    return [value UTF8String];
}
void WindLegacy_AllowNotifications(void (*reply)(int))
{
    UIApplication *app = [UIApplication sharedApplication];
    if ([app respondsToSelector:@selector(registerUserNotificationSettings:)]) {
        windPermissionReply = reply;
        [app registerUserNotificationSettings:[UIUserNotificationSettings settingsForTypes:UIUserNotificationTypeAlert | UIUserNotificationTypeSound categories:nil]];
    } else reply(1);
}
void WindLegacy_ClearNotifications(void)
{
    UIApplication *app = [UIApplication sharedApplication];
    for (UILocalNotification *note in app.scheduledLocalNotifications)
        if ([note.userInfo objectForKey:@"windPayload"]) [app cancelLocalNotification:note];
}
void WindLegacy_AddNotification(double unixTime,const char *title,const char *body,const char *payload)
{
    UILocalNotification *note = [[[UILocalNotification alloc] init] autorelease];
    if ([note respondsToSelector:@selector(setAlertTitle:)]) note.alertTitle = [NSString stringWithUTF8String:title];
    note.alertBody = [NSString stringWithUTF8String:body];
    note.fireDate = [NSDate dateWithTimeIntervalSince1970:unixTime];
    note.soundName = UILocalNotificationDefaultSoundName;
    note.userInfo = [NSDictionary dictionaryWithObject:[NSString stringWithUTF8String:payload] forKey:@"windPayload"];
    [[UIApplication sharedApplication] scheduleLocalNotification:note];
}
char *WindLegacy_CopyClipboardText(void)
{
    const char *text = [[[UIPasteboard generalPasteboard] string] UTF8String];
    return text == NULL ? NULL : strdup(text);
}
void WindLegacy_FreeClipboardText(char *text)
{
    free(text);
}
void WindLegacy_SetClipboardText(const char *text)
{
    [UIPasteboard generalPasteboard].string = [NSString stringWithUTF8String:text ? text : ""];
}
int WindLegacy_KeyboardHeight(void)
{
    return keyboardHeight;
}

void WindLegacy_Vibrate(void)
{
    AudioServicesPlaySystemSound(kSystemSoundID_Vibrate);
}

static void AudioOutput(void *user, AudioQueueRef queue, AudioQueueBufferRef buffer)
{
    @autoreleasepool
    {
        callbacks.audio(callbacks.user_data, (float *)buffer->mAudioData, audioFrames);
        buffer->mAudioDataByteSize = audioFrames * 2 * sizeof(float);
        AudioQueueEnqueueBuffer(queue, buffer, 0, NULL);
    }
}
int WindLegacy_StartAudio(void)
{
    [[AVAudioSession sharedInstance] setCategory:AVAudioSessionCategoryPlayback
                                     withOptions:AVAudioSessionCategoryOptionMixWithOthers
                                           error:NULL];
    [[AVAudioSession sharedInstance] setActive:YES error:NULL];
    AudioStreamBasicDescription format = {0};
    format.mSampleRate = 44100;
    format.mFormatID = kAudioFormatLinearPCM;
    format.mFormatFlags = kAudioFormatFlagIsFloat | kAudioFormatFlagIsPacked | kAudioFormatFlagsNativeEndian;
    format.mBytesPerPacket = format.mBytesPerFrame = 2 * sizeof(float);
    format.mFramesPerPacket = 1;
    format.mChannelsPerFrame = 2;
    format.mBitsPerChannel = 32;
    OSStatus result = AudioQueueNewOutput(&format, AudioOutput, NULL, NULL, NULL, 0, &audioQueue);
    if (result)
    {
        return result;
    }
    for (int i = 0; i < 3; i++)
    {
        result = AudioQueueAllocateBuffer(audioQueue, audioFrames * 2 * sizeof(float), &audioBuffers[i]);
        if (result)
        {
            return result;
        }
        memset(audioBuffers[i]->mAudioData, 0, audioFrames * 2 * sizeof(float));
        audioBuffers[i]->mAudioDataByteSize = audioFrames * 2 * sizeof(float);
        result = AudioQueueEnqueueBuffer(audioQueue, audioBuffers[i], 0, NULL);
        if (result)
        {
            return result;
        }
    }
    return AudioQueueStart(audioQueue, NULL);
}
void WindLegacy_SetAudioActive(int active)
{
    if (!audioQueue)
    {
        return;
    }
    if (active)
    {
        [[AVAudioSession sharedInstance] setActive:YES error:NULL];
        AudioQueueStart(audioQueue, NULL);
    }
    else
    {
        AudioQueuePause(audioQueue);
    }
}

void WindLegacy_Stop(void)
{
    WindLegacy_SetGravityActive(0);
    if (audioQueue)
    {
        AudioQueueStop(audioQueue, true);
        AudioQueueDispose(audioQueue, true);
        audioQueue = NULL;
    }
    [host.link invalidate];
    host.link = nil;
    host.gameView.userInteractionEnabled = NO;
    host.editor.delegate = nil;
    [[NSNotificationCenter defaultCenter] removeObserver:host];
    host.initialized = NO;
    memset(&callbacks, 0, sizeof(callbacks));
}
