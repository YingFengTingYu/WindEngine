#import <UIKit/UIKit.h>

extern UIView *WindVisionGameView(void);
typedef int (*AccessibilityAction)(void *, int, int, double);
static AccessibilityAction perform;
static void *actionContext;

@interface WindElement : UIAccessibilityElement
@property(nonatomic, strong) NSDictionary *node;
@end
static NSDictionary<NSNumber *, WindElement *> *elements;

@implementation WindElement
- (BOOL)invoke:(int)action value:(double)value
{
    NSNumber *key = self.node[@"id"];
    return perform && elements[key] == self && perform(actionContext, key.intValue, action, value);
}

- (BOOL)accessibilityActivate
{
    int actions = [self.node[@"actions"] intValue];
    return [self invoke:(actions & 4) ? 4 : (actions & 2) ? 2 : 1 value:0];
}

- (void)adjust:(int)direction
{
    NSNumber *number = self.node[@"number"];
    if (!number)
        return;
    double lo = [self.node[@"min"] doubleValue], hi = [self.node[@"max"] doubleValue];
    double step = [self.node[@"step"] doubleValue];
    double value = number.doubleValue + direction * (step > 0 ? step : (hi - lo) / 10);
    [self invoke:8 value:fmax(lo, fmin(hi, value))];
}

- (void)accessibilityIncrement
{
    [self adjust:1];
}
- (void)accessibilityDecrement
{
    [self adjust:-1];
}
- (void)accessibilityElementDidBecomeFocused
{
    if (!CGRectIntersectsRect(self.accessibilityFrameInContainerSpace, WindVisionGameView().bounds))
        [self invoke:32 value:0];
}
@end

static NSString *Text(id value)
{
    return [value isKindOfClass:NSString.class] ? value : nil;
}

void WindLegacy_SetAccessibility(const uint8_t *bytes, int length, void *context, AccessibilityAction action)
{
    UIView *view = WindVisionGameView();
    perform = action;
    actionContext = context;
    if (!bytes || length <= 0)
    {
        view.accessibilityElements = nil;
        elements = nil;
        return;
    }
    NSData *data = [NSData dataWithBytes:bytes length:(NSUInteger)length];
    NSArray *nodes = [NSJSONSerialization JSONObjectWithData:data options:0 error:NULL];
    if (![nodes isKindOfClass:NSArray.class])
        return;
    NSMutableArray *ordered = [NSMutableArray arrayWithCapacity:nodes.count];
    NSMutableDictionary *next = [NSMutableDictionary dictionaryWithCapacity:nodes.count];
    CGRect bounds = view.bounds;
    for (NSDictionary *node in nodes)
    {
        NSNumber *key = node[@"id"];
        WindElement *element = elements[key] ?: [[WindElement alloc] initWithAccessibilityContainer:view];
        element.node = node;
        element.accessibilityLabel = Text(node[@"name"]);
        element.accessibilityHint = Text(node[@"hint"]);
        element.accessibilityValue = Text(node[@"value"]);
        NSString *role = node[@"role"];
        UIAccessibilityTraits traits = UIAccessibilityTraitNone;
        if ([role isEqualToString:@"Button"] || [role isEqualToString:@"Toggle"])
            traits = UIAccessibilityTraitButton;
        else if ([role isEqualToString:@"Link"])
            traits = UIAccessibilityTraitLink;
        else if ([role isEqualToString:@"Text"])
            traits = UIAccessibilityTraitStaticText;
        else if ([role isEqualToString:@"Slider"])
            traits = UIAccessibilityTraitAdjustable;
        if (![node[@"enabled"] boolValue])
            traits |= UIAccessibilityTraitNotEnabled;
        if ([node[@"checked"] boolValue])
            traits |= UIAccessibilityTraitSelected;
        element.accessibilityTraits = traits;
        element.accessibilityFrameInContainerSpace =
            CGRectMake(bounds.origin.x + [node[@"x"] doubleValue] * bounds.size.width,
                       bounds.origin.y + [node[@"y"] doubleValue] * bounds.size.height,
                       [node[@"w"] doubleValue] * bounds.size.width, [node[@"h"] doubleValue] * bounds.size.height);
        [ordered addObject:element];
        next[key] = element;
    }
    BOOL changed = ![view.accessibilityElements isEqualToArray:ordered];
    view.isAccessibilityElement = NO;
    view.accessibilityElements = ordered;
    elements = next;
    if (changed && UIAccessibilityIsVoiceOverRunning())
        UIAccessibilityPostNotification(UIAccessibilityLayoutChangedNotification, nil);
}
