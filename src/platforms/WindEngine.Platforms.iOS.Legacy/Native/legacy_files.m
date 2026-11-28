#import <UIKit/UIKit.h>
#import <Foundation/Foundation.h>

typedef void (*LegacyFileCompletion)(int request, const char* path, const char* error);
static LegacyFileCompletion fileCompletion;

NS_CLASS_AVAILABLE_IOS(8_0)
@interface LegacyDocumentDelegate : NSObject <UIDocumentPickerDelegate>
@property(nonatomic) int request;
@property(nonatomic) BOOL exporting;
@property(nonatomic) BOOL finished;
@property(nonatomic, copy) NSString* temporaryDirectory;
@property(nonatomic, weak) UIDocumentPickerViewController* picker;
- (void)complete:(NSString*)path error:(NSString*)error;
@end
static id activeDocumentDelegate;

@implementation LegacyDocumentDelegate
- (void)complete:(NSString*)path error:(NSString*)error
{
    if (self.finished) { return; }
    self.finished = YES;
    int request = self.request;
    UIViewController* presenter = self.picker.presentingViewController;
    void (^finish)(void) = ^{
        if (activeDocumentDelegate == self) { activeDocumentDelegate = nil; }
        if (fileCompletion) { fileCompletion(request, [path UTF8String], [error UTF8String]); }
    };
    if (presenter && !self.picker.isBeingDismissed) {
        [presenter dismissViewControllerAnimated:YES completion:finish];
    } else {
        dispatch_async(dispatch_get_main_queue(), finish);
    }
}
- (void)documentPicker:(UIDocumentPickerViewController*)controller didPickDocumentAtURL:(NSURL*)url
{
    if (self.exporting) {
        [self complete:url.absoluteString error:nil];
        return;
    }
    // Import mode provides a local copy. Keep our own copy until C# closes it.
    NSString* name = url.lastPathComponent;
    if (!url.isFileURL || name.length == 0 || [name isEqualToString:@"."] || [name isEqualToString:@".."]) {
        [self complete:nil error:@"The document provider did not return a local file."];
        return;
    }
    NSString* destination = [self.temporaryDirectory stringByAppendingPathComponent:name];
    NSError* error = nil;
    BOOL copied = [[NSFileManager defaultManager] copyItemAtURL:url toURL:[NSURL fileURLWithPath:destination] error:&error];
    [self complete:copied ? destination : nil error:copied ? nil : error.localizedDescription];
}
- (void)documentPickerWasCancelled:(UIDocumentPickerViewController*)controller
{
    [self complete:nil error:nil];
}
@end

void WindLegacy_ConfigureFiles(LegacyFileCompletion completion) { fileCompletion = completion; }

int WindLegacy_CanPickFiles(void)
{
    return NSClassFromString(@"UIDocumentPickerViewController") != Nil;
}

// Class lookup provides the iOS 8 guard without Clang's newer
// __availability_version_check runtime, which the iOS 9.3 SDK cannot link.
#pragma clang diagnostic push
#pragma clang diagnostic ignored "-Wunguarded-availability"
static void PresentDocumentPicker(int request, BOOL exporting, NSString* path)
{
    @try {
    if (WindLegacy_CanPickFiles()) {
        UIViewController* root = [UIApplication sharedApplication].keyWindow.rootViewController;
        while (root.presentedViewController) { root = root.presentedViewController; }
        if (!root || activeDocumentDelegate) {
            if (fileCompletion) { fileCompletion(request, NULL, "A document operation cannot be presented right now."); }
            return;
        }
        UIDocumentPickerViewController* picker;
        if (exporting) {
            picker = [[UIDocumentPickerViewController alloc] initWithURL:[NSURL fileURLWithPath:path] inMode:UIDocumentPickerModeExportToService];
        } else {
            picker = [[UIDocumentPickerViewController alloc] initWithDocumentTypes:@[@"public.data"] inMode:UIDocumentPickerModeImport];
        }
        LegacyDocumentDelegate* delegate = [[LegacyDocumentDelegate alloc] init];
        delegate.request = request;
        delegate.exporting = exporting;
        delegate.temporaryDirectory = exporting ? nil : path;
        delegate.picker = picker;
        activeDocumentDelegate = delegate;
        picker.delegate = delegate;
        picker.modalPresentationStyle = UIModalPresentationFormSheet;
        [root presentViewController:picker animated:YES completion:nil];
    } else if (fileCompletion) {
        fileCompletion(request, NULL, NULL);
    }
    } @catch (NSException* exception) {
        // Objective-C exceptions must not unwind through NativeAOT frames.
        NSString* message = [NSString stringWithFormat:@"%@: %@", exception.name, exception.reason];
        NSLog(@"Legacy document picker failure: %@", message);
        if (activeDocumentDelegate) {
            [activeDocumentDelegate complete:nil error:message];
        } else if (fileCompletion) {
            fileCompletion(request, NULL, [message UTF8String]);
        }
    }
}

#pragma clang diagnostic pop

void WindLegacy_PickFile(int request, const char* temporaryDirectory)
{
    PresentDocumentPicker(request, NO, [NSString stringWithUTF8String:temporaryDirectory]);
}
void WindLegacy_SaveFile(int request, const char* path)
{
    PresentDocumentPicker(request, YES, [NSString stringWithUTF8String:path]);
}

int WindLegacy_OpenUrl(const char* url)
{
    NSURL* target = [NSURL URLWithString:[NSString stringWithUTF8String:url]];
    return target && [[UIApplication sharedApplication] openURL:target];
}

void WindLegacy_ShowException(const char* title, const char* message)
{
    UIAlertView* alert = [[UIAlertView alloc] initWithTitle:[NSString stringWithUTF8String:title]
        message:[NSString stringWithUTF8String:message] delegate:nil cancelButtonTitle:@"OK" otherButtonTitles:nil];
    [alert show];
}
