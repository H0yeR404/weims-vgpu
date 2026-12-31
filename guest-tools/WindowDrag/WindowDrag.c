// SPDX-License-Identifier: GPL-2.0-or-later
// Shared by Guest Tools and the standalone regression harness.
#include <ApplicationServices/ApplicationServices.h>
#include <stdio.h>
#include <string.h>
#include "TitleBar.h"
#include "WindowDrag.h"

static AXUIElementRef system_wide, target;
static CFMachPortRef tap;
static CFRunLoopSourceRef source;
static CGPoint origin;
static Bounds initial;
static bool pending, active, empty_toolbar;
static const char *trace;
static int handled, hits, changes, failures;
static const char *role = "unknown";

static void report(const char *stage)
{
    if (!trace)
        return;
    FILE *f = fopen(trace, "a");
    if (f) {
        fprintf(f, "%s %s h=%d m=%d n=%d e=%d\n", stage, role, hits, handled, changes, failures);
        fclose(f);
    }
}

static CFTypeRef attribute(AXUIElementRef elem, CFStringRef name)
{
    CFTypeRef value = NULL;
    if (AXUIElementCopyAttributeValue(elem, name, &value) != kAXErrorSuccess)
        return NULL;
    return value;
}

static bool bounds(AXUIElementRef elem, Bounds *out)
{
    CFTypeRef p = attribute(elem, CFSTR("AXPosition"));
    if (!p)
        return false;
    CFTypeRef s = attribute(elem, CFSTR("AXSize"));
    CGPoint point;
    CGSize size;
    bool ok = s && CFGetTypeID(p) == AXValueGetTypeID() && CFGetTypeID(s) == AXValueGetTypeID() &&
        AXValueGetValue((AXValueRef)p, kAXValueCGPointType, &point) &&
        AXValueGetValue((AXValueRef)s, kAXValueCGSizeType, &size);
    CFRelease(p);
    if (s)
        CFRelease(s);
    if (ok)
        *out = (Bounds){point.x, point.y, size.width, size.height};
    return ok;
}

static AXUIElementRef title_at(CGPoint at)
{
    AXUIElementRef elem = NULL;
    role = "miss";
    if (AXUIElementCopyElementAtPosition(system_wide, at.x, at.y, &elem) != kAXErrorSuccess)
        return NULL;
    CFTypeRef r = attribute(elem, CFSTR("AXRole"));
    bool window = r && CFEqual(r, CFSTR("AXWindow"));
    bool toolbar = r && CFEqual(r, CFSTR("AXToolbar"));
    bool group = r && CFEqual(r, CFSTR("AXGroup"));
    bool spacer = r && (CFEqual(r, CFSTR("AXSpacer")) || CFEqual(r, CFSTR("AXToolbarItem")));
    bool text = r && CFEqual(r, CFSTR("AXStaticText"));
    bool button = r && CFEqual(r, CFSTR("AXButton"));
    bool blocked = !r || button || CFEqual(r, CFSTR("AXImage")) ||
        CFEqual(r, CFSTR("AXTextField")) || CFEqual(r, CFSTR("AXTextArea")) ||
        CFEqual(r, CFSTR("AXPopUpButton")) || CFEqual(r, CFSTR("AXMenuButton")) ||
        CFEqual(r, CFSTR("AXTabGroup")) || CFEqual(r, CFSTR("AXRadioButton")) ||
        CFEqual(r, CFSTR("AXRow")) || CFEqual(r, CFSTR("AXOutline")) ||
        CFEqual(r, CFSTR("AXLink")) || CFEqual(r, CFSTR("AXScrollBar")) ||
        CFEqual(r, CFSTR("AXGrowArea")) || CFEqual(r, CFSTR("AXSplitter"));
    role = window ? "window" : toolbar ? "toolbar" : group ? "group" :
           spacer ? "spacer" : text ? "text" : button ? "button" :
           blocked ? "control" : r && CFEqual(r, CFSTR("AXUnknown")) ? "unknown" : "other";
    if (r)
        CFRelease(r);
    AXUIElementRef w = NULL;
    if (window)
        w = (AXUIElementRef)CFRetain(elem);
    else if (!blocked)
        w = (AXUIElementRef)attribute(elem, CFSTR("AXWindow"));
    // Finder can expose a flexible space as a separate accessibility item.
    // Only a bare toolbar or a non-actionable spacer can start before motion.
    empty_toolbar = toolbar;
    if (w && spacer) {
        CFArrayRef actions = NULL;
        if (AXUIElementCopyActionNames(elem, &actions) == kAXErrorSuccess) {
            empty_toolbar = CFArrayGetCount(actions) == 0;
            CFRelease(actions);
        }
    }
    CFRelease(elem);
    if (!w)
        return NULL;

    CFTypeRef sub = attribute(w, CFSTR("AXSubrole"));
    bool standard = sub && CFEqual(sub, CFSTR("AXStandardWindow"));
    if (sub)
        CFRelease(sub);
    AXUIElementRef close = standard ? (AXUIElementRef)attribute(w, CFSTR("AXCloseButton")) : NULL;
    Bounds b;
    Boolean writable = false;
    bool ok = close && bounds(close, &b) && bounds(w, &initial) &&
              AXUIElementIsAttributeSettable(w, CFSTR("AXPosition"), &writable) == kAXErrorSuccess && writable &&
              in_title_bar(initial, b, at.x, at.y);
    if (close)
        CFRelease(close);
    if (!ok) {
        CFRelease(w);
        return NULL;
    }
    ++hits;
    return w;
}

static void reset_drag(void)
{
    if (target)
        CFRelease(target);
    target = NULL;
    pending = false;
    active = false;
    empty_toolbar = false;
}

static CGEventRef mouse(CGEventTapProxy proxy, CGEventType type, CGEventRef event, void *context)
{
    (void)proxy;
    (void)context;
    if (type == kCGEventTapDisabledByTimeout || type == kCGEventTapDisabledByUserInput) {
        reset_drag();
        ++failures;
        if (type == kCGEventTapDisabledByTimeout)
            CGEventTapEnable(tap, true);
        return event;
    }
    if (type == kCGEventLeftMouseUp) {
        if (target || (!pending && strcmp(role, "idle")))
            report("up");
        reset_drag();
        role = "idle";
        return event;
    }
    CGEventFlags mods = kCGEventFlagMaskCommand | kCGEventFlagMaskControl |
                        kCGEventFlagMaskAlternate | kCGEventFlagMaskShift | kCGEventFlagMaskSecondaryFn;
    if (CGEventGetFlags(event) & mods) {
        reset_drag();
        return event;
    }
    CGPoint pt = CGEventGetLocation(event);
    if (type == kCGEventLeftMouseDown) {
        reset_drag();
        origin = pt;
        role = "idle";
        pending = CGEventGetIntegerValueField(event, kCGMouseEventClickState) == 1;
        return event;
    }
    if (type != kCGEventLeftMouseDragged)
        return event;
    // Ordinary clicks never wait for an Accessibility call. Hit-test the
    // original press before passing through the first native drag event.
    if (pending) {
        pending = false;
        target = title_at(origin);
    }
    if (!target)
        return event;
    double dx = pt.x - origin.x, dy = pt.y - origin.y;
    if (!active) {
        if (dx*dx + dy*dy < 4)
            return event;
        Bounds now;
        if (!bounds(target, &now) || now.width != initial.width || now.height != initial.height) {
            reset_drag();
            return event;
        }
        // A toolbar can be stuck from the first pixel. An ambiguous hit must
        // demonstrate that it is actually moving the same intact window.
        if (!empty_toolbar && !moved_together(initial, now, dx, dy))
            return event;
        active = true;
        ++handled;
    }
    CGPoint dest = {initial.x + dx, initial.y + dy};
    AXValueRef value = AXValueCreate(kAXValueCGPointType, &dest);
    AXError err = AXUIElementSetAttributeValue(target, CFSTR("AXPosition"), value);
    CFRelease(value);
    if (err != kAXErrorSuccess) {
        ++failures;
        reset_drag();
        return event;
    }
    ++changes;
    return NULL;
}

void WeimsDragStop(void)
{
    if (source) {
        CFRunLoopRemoveSource(CFRunLoopGetCurrent(), source, kCFRunLoopCommonModes);
        CFRelease(source);
        source = NULL;
    }
    if (tap) {
        CFMachPortInvalidate(tap);
        CFRelease(tap);
        tap = NULL;
    }
    reset_drag();
    role = "idle";
    if (system_wide) {
        CFRelease(system_wide);
        system_wide = NULL;
    }
}

bool WeimsDragRunning(void)
{
    return tap && CGEventTapIsEnabled(tap) && AXIsProcessTrusted();
}

int WeimsDragStart(bool prompt)
{
    if (WeimsDragRunning())
        return WeimsDragOK;
    WeimsDragStop();
    if (prompt && !AXIsProcessTrusted()) {
        const void *keys[] = {kAXTrustedCheckOptionPrompt};
        const void *vals[] = {kCFBooleanTrue};
        CFDictionaryRef options = CFDictionaryCreate(NULL, keys, vals, 1,
            &kCFTypeDictionaryKeyCallBacks, &kCFTypeDictionaryValueCallBacks);
        AXIsProcessTrustedWithOptions(options);
        CFRelease(options);
        report("waiting");
        // The permission prompt is asynchronous. Start a fresh process after
        // approval, as a pending trust decision can be cached per process.
        return WeimsDragNeedsAccess;
    }
    if (!AXIsProcessTrusted())
        return WeimsDragNeedsAccess;
    system_wide = AXUIElementCreateSystemWide();
    if (!system_wide || AXUIElementSetMessagingTimeout(system_wide, 0.025f) != kAXErrorSuccess) {
        WeimsDragStop();
        return WeimsDragAXError;
    }
    CGEventMask mask = CGEventMaskBit(kCGEventLeftMouseDown) |
                       CGEventMaskBit(kCGEventLeftMouseDragged) | CGEventMaskBit(kCGEventLeftMouseUp);
    tap = CGEventTapCreate(kCGSessionEventTap, kCGHeadInsertEventTap, kCGEventTapOptionDefault,
                           mask, mouse, NULL);
    if (tap)
        source = CFMachPortCreateRunLoopSource(NULL, tap, 0);
    if (!source) {
        report("no-tap");
        WeimsDragStop();
        return WeimsDragTapError;
    }
    CFRunLoopAddSource(CFRunLoopGetCurrent(), source, kCFRunLoopCommonModes);
    CGEventTapEnable(tap, true);
    if (!WeimsDragRunning()) {
        WeimsDragStop();
        return WeimsDragTapError;
    }
    report("position-v2");
    return WeimsDragOK;
}

#ifndef WEIMS_GUEST_TOOLS
int main(int argc, char **argv)
{
    bool prompt = false;
    for (int i = 1; i < argc; ++i) {
        if (!strcmp(argv[i], "--prompt"))
            prompt = true;
        else if (!strcmp(argv[i], "--trace") && i + 1 < argc)
            trace = argv[++i];
        else
            return 2;
    }
    int result = WeimsDragStart(prompt);
    if (result != WeimsDragOK)
        return result;
    CFRunLoopRun();
    WeimsDragStop();
    return 0;
}
#endif
