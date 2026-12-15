#import <UserNotifications/UserNotifications.h>

static NSString *const prefix = @"wind.local.";
static NSString *const payloadKey = @"WindEngine.NotificationPayload";
static NSMutableArray<NSString *> *pending, *received;

void WindVisionActivate(UNNotificationResponse *response)
{
    UNNotificationRequest *request = response.notification.request;
    NSString *payload = request.content.userInfo[payloadKey];
    if (![request.identifier hasPrefix:prefix] || ![payload isKindOfClass:NSString.class])
        return;
    dispatch_async(dispatch_get_main_queue(), ^{
      if (!pending)
      {
          pending = [NSMutableArray new];
          received = [NSMutableArray new];
      }
      if ([received containsObject:request.identifier])
          return;
      if (received.count == 32)
          [received removeObjectAtIndex:0];
      if (pending.count == 32)
          [pending removeObjectAtIndex:0];
      [received addObject:request.identifier];
      [pending addObject:payload];
    });
}

void WindVisionDrainNotifications(void *context, void (*receive)(void *, const char *))
{
    for (NSString *payload in pending)
        receive(context, payload.UTF8String);
    [pending removeAllObjects];
}

@interface WindNotifications : NSObject <UNUserNotificationCenterDelegate>
@end

@implementation WindNotifications
- (void)userNotificationCenter:(UNUserNotificationCenter *)center
    didReceiveNotificationResponse:(UNNotificationResponse *)response
             withCompletionHandler:(void (^)(void))complete
{
    WindVisionActivate(response);
    complete();
}

- (void)userNotificationCenter:(UNUserNotificationCenter *)center
       willPresentNotification:(UNNotification *)notification
         withCompletionHandler:(void (^)(UNNotificationPresentationOptions))complete
{
    complete(UNNotificationPresentationOptionBanner | UNNotificationPresentationOptionList |
             UNNotificationPresentationOptionSound);
}
@end

void WindVisionPrepareNotifications(void)
{
    static WindNotifications *delegate;
    delegate = [WindNotifications new];
    UNUserNotificationCenter.currentNotificationCenter.delegate = delegate;
}

void WindVisionRequestNotifications(void *context, void (*complete)(void *, int))
{
    [UNUserNotificationCenter.currentNotificationCenter
        requestAuthorizationWithOptions:UNAuthorizationOptionAlert | UNAuthorizationOptionSound
                      completionHandler:^(BOOL granted, NSError *error) {
                        complete(context, granted && !error);
                      }];
}

// Only remove identifiers from the last WindEngine batch. Other app notifications are independent.
void WindVisionReplaceNotificationIds(const char *identifiers)
{
    UNUserNotificationCenter *center = UNUserNotificationCenter.currentNotificationCenter;
    NSUserDefaults *defaults = NSUserDefaults.standardUserDefaults;
    NSString *key = [prefix stringByAppendingString:@"ids"];
    NSArray *old = [defaults stringArrayForKey:key];
    if (old.count)
    {
        [center removePendingNotificationRequestsWithIdentifiers:old];
        [center removeDeliveredNotificationsWithIdentifiers:old];
    }
    [defaults setObject:*identifiers ? [@(identifiers) componentsSeparatedByString:@","] : @[] forKey:key];
}

void WindVisionSchedule(void *context, void (*complete)(void *, int), const char *identifier, double due,
                        const char *title, const char *body, const char *payload)
{
    UNMutableNotificationContent *content = [UNMutableNotificationContent new];
    content.title = @(title);
    content.body = @(body);
    content.sound = UNNotificationSound.defaultSound;
    content.userInfo = @{payloadKey : @(payload)};
    NSTimeInterval delay = MAX(1.0, due - NSDate.date.timeIntervalSince1970);
    UNNotificationTrigger *trigger = [UNTimeIntervalNotificationTrigger triggerWithTimeInterval:delay repeats:NO];
    UNNotificationRequest *request = [UNNotificationRequest requestWithIdentifier:@(identifier)
                                                                          content:content
                                                                          trigger:trigger];
    [UNUserNotificationCenter.currentNotificationCenter addNotificationRequest:request
                                                         withCompletionHandler:^(NSError *error) {
                                                           complete(context, !error);
                                                         }];
}
