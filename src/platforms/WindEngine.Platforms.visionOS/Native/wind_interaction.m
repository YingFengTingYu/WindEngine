#import <UIKit/UIKit.h>
#import <UniformTypeIdentifiers/UniformTypeIdentifiers.h>

extern UIView *WindVisionGameView(void);

static UIViewController *Presenter(void)
{
    UIViewController *root = WindVisionGameView().window.rootViewController;
    while (root.presentedViewController)
        root = root.presentedViewController;
    return root.isBeingDismissed ? nil : root;
}

void WindVisionOpenUrl(const char *value, void *context, void (*complete)(void *, int))
{
    NSURL *url = [NSURL URLWithString:@(value)];
    dispatch_async(dispatch_get_main_queue(), ^{
      if (!url)
      {
          complete(context, 0);
          return;
      }
      [UIApplication.sharedApplication openURL:url
          options:@{}
          completionHandler:^(BOOL success) {
            complete(context, success ? 1 : 0);
          }];
    });
}

void WindVisionShowException(const char *caption, const char *description)
{
    NSString *title = @(caption), *message = @(description);
    dispatch_async(dispatch_get_main_queue(), ^{
      UIViewController *root = Presenter();
      if (!root)
      {
          NSLog(@"%@: %@", title, message);
          return;
      }
      UIAlertController *alert = [UIAlertController alertControllerWithTitle:title
                                                                     message:message
                                                              preferredStyle:UIAlertControllerStyleAlert];
      [alert addAction:[UIAlertAction actionWithTitle:@"OK" style:UIAlertActionStyleDefault handler:nil]];
      [root presentViewController:alert animated:YES completion:nil];
    });
}

typedef void (*FileCompletion)(int, const char *, const char *);
static FileCompletion completeFile;

@interface WindPicker : NSObject <UIDocumentPickerDelegate, UIAdaptivePresentationControllerDelegate>
@property(nonatomic) int request;
@property(nonatomic, copy) NSString *directory;
@end

static WindPicker *activePicker;

@implementation WindPicker
- (void)finish:(NSString *)path error:(NSString *)error
{
    if (activePicker != self)
        return;
    int request = self.request;
    activePicker = nil;
    completeFile(request, path.UTF8String, error.UTF8String);
}

- (void)presentationControllerDidDismiss:(UIPresentationController *)controller
{
    [self finish:nil error:nil];
}

- (void)documentPickerWasCancelled:(UIDocumentPickerViewController *)controller
{
    [self finish:nil error:nil];
}

- (void)documentPicker:(UIDocumentPickerViewController *)controller didPickDocumentsAtURLs:(NSArray<NSURL *> *)urls
{
    NSURL *url = urls.firstObject;
    if (!self.directory || !url)
    {
        [self finish:url.absoluteString error:nil];
        return;
    }
    NSString *name = url.lastPathComponent;
    if (!url.isFileURL || !name.length || [name isEqualToString:@"."] || [name isEqualToString:@".."] ||
        [name containsString:@"/"])
    {
        [self finish:nil error:@"The document provider did not return a file."];
        return;
    }
    // asCopy gives the app a local URL. Keep our copy until the managed stream opens.
    NSString *destination = [self.directory stringByAppendingPathComponent:name];
    NSError *error = nil;
    BOOL copied = [NSFileManager.defaultManager copyItemAtURL:url
                                                        toURL:[NSURL fileURLWithPath:destination]
                                                        error:&error];
    [self finish:copied ? destination : nil error:error.localizedDescription];
}
@end

void WindVisionCancelPicker(void)
{
    [activePicker finish:nil error:nil];
}
void WindLegacy_ConfigureFiles(FileCompletion callback)
{
    completeFile = callback;
}
int WindLegacy_CanPickFiles(void)
{
    return 1;
}

static void PresentPicker(int request, NSString *path, BOOL exporting)
{
    dispatch_async(dispatch_get_main_queue(), ^{
      UIViewController *root = Presenter();
      if (!root || activePicker)
      {
          completeFile(request, NULL, "Cannot present a document picker.");
          return;
      }
      UIDocumentPickerViewController *picker =
          exporting ? [[UIDocumentPickerViewController alloc] initForExportingURLs:@[ [NSURL fileURLWithPath:path] ]
                                                                            asCopy:YES]
                    : [[UIDocumentPickerViewController alloc] initForOpeningContentTypes:@[ UTTypeData ] asCopy:YES];
      activePicker = [WindPicker new];
      activePicker.request = request;
      activePicker.directory = exporting ? nil : path;
      picker.delegate = activePicker;
      picker.presentationController.delegate = activePicker;
      [root presentViewController:picker animated:YES completion:nil];
    });
}

void WindLegacy_PickFile(int request, const char *directory)
{
    PresentPicker(request, @(directory), NO);
}
void WindLegacy_SaveFile(int request, const char *path)
{
    PresentPicker(request, @(path), YES);
}
