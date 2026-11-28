#import <UIKit/UIKit.h>

// Backing store for Haptics.cs. Styles: 0=light,1=medium,2=heavy,3=soft,4=rigid (Impact);
// 0=success,1=warning,2=error (Notification). Generators are created once and re-prepared after every
// fire so there's no latency on the next call (Apple's recommended pattern).
static UIImpactFeedbackGenerator *ozLightGen;
static UIImpactFeedbackGenerator *ozMediumGen;
static UIImpactFeedbackGenerator *ozHeavyGen;
static UIImpactFeedbackGenerator *ozSoftGen;
static UIImpactFeedbackGenerator *ozRigidGen;
static UINotificationFeedbackGenerator *ozNotifyGen;
static UISelectionFeedbackGenerator *ozSelectGen;
static BOOL ozReady = NO;

static void OZEnsureGenerators(void)
{
    if (ozReady) return;
    ozReady = YES;
    ozLightGen = [[UIImpactFeedbackGenerator alloc] initWithStyle:UIImpactFeedbackStyleLight];
    ozMediumGen = [[UIImpactFeedbackGenerator alloc] initWithStyle:UIImpactFeedbackStyleMedium];
    ozHeavyGen = [[UIImpactFeedbackGenerator alloc] initWithStyle:UIImpactFeedbackStyleHeavy];
    if (@available(iOS 13.0, *))
    {
        ozSoftGen = [[UIImpactFeedbackGenerator alloc] initWithStyle:UIImpactFeedbackStyleSoft];
        ozRigidGen = [[UIImpactFeedbackGenerator alloc] initWithStyle:UIImpactFeedbackStyleRigid];
    }
    ozNotifyGen = [[UINotificationFeedbackGenerator alloc] init];
    ozSelectGen = [[UISelectionFeedbackGenerator alloc] init];
    [ozLightGen prepare];
    [ozMediumGen prepare];
    [ozHeavyGen prepare];
    [ozSoftGen prepare];
    [ozRigidGen prepare];
    [ozNotifyGen prepare];
    [ozSelectGen prepare];
}

static void OZRunOnMain(void (^block)(void))
{
    if ([NSThread isMainThread]) block();
    else dispatch_async(dispatch_get_main_queue(), block);
}

extern "C" {

void OZ_HapticPrepare(void)
{
    OZRunOnMain(^{
        OZEnsureGenerators();
    });
}

void OZ_HapticImpact(int style)
{
    OZRunOnMain(^{
        OZEnsureGenerators();
        UIImpactFeedbackGenerator *gen = ozLightGen;
        switch (style)
        {
            case 1: gen = ozMediumGen; break;
            case 2: gen = ozHeavyGen; break;
            case 3: if (@available(iOS 13.0, *)) gen = ozSoftGen; break;
            case 4: if (@available(iOS 13.0, *)) gen = ozRigidGen; break;
            default: break;
        }
        if (gen == nil) return;
        [gen impactOccurred];
        [gen prepare];
    });
}

void OZ_HapticNotification(int type)
{
    OZRunOnMain(^{
        OZEnsureGenerators();
        UINotificationFeedbackType t = UINotificationFeedbackTypeSuccess;
        if (type == 1) t = UINotificationFeedbackTypeWarning;
        else if (type == 2) t = UINotificationFeedbackTypeError;
        [ozNotifyGen notificationOccurred:t];
        [ozNotifyGen prepare];
    });
}

void OZ_HapticSelection(void)
{
    OZRunOnMain(^{
        OZEnsureGenerators();
        [ozSelectGen selectionChanged];
        [ozSelectGen prepare];
    });
}

}
