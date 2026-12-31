// SPDX-License-Identifier: GPL-2.0-or-later
// Exercise the actual callback without access to the host's mouse or a live VM.
#include <assert.h>
#define WEIMS_GUEST_TOOLS
#include "../WindowDrag/WindowDrag.c"

const CFStringRef kAXTrustedCheckOptionPrompt = "prompt", kCFRunLoopCommonModes = "common";
const void *const kCFBooleanTrue = "true";
const char kCFTypeDictionaryKeyCallBacks = 0, kCFTypeDictionaryValueCallBacks = 0;
static bool trust = true, no_source = false, no_tap = false, no_ax = false;
static int invalid = 0, removed = 0, prompts = 0;
void CFMachPortInvalidate(CFMachPortRef p)
{
    assert(p);
    ++invalid;
}
void CFRunLoopRemoveSource(void *p, CFRunLoopSourceRef r, CFStringRef m)
{
    assert(p && r && m);
    ++removed;
}
bool CGEventTapIsEnabled(CFMachPortRef p) { return p != NULL; }
unsigned char AXIsProcessTrusted(void) { return trust; }
unsigned char AXIsProcessTrustedWithOptions(CFDictionaryRef r)
{
    assert(r);
    ++prompts;
    return 1;
}
CFDictionaryRef CFDictionaryCreate(void *a, const void **b, const void **c, long n, const void *d,
                                   const void *e)
{
    assert(!a && b && c && n == 1 && d && e);
    return d;
}
AXUIElementRef AXUIElementCreateSystemWide(void) { return "system"; }
AXError AXUIElementSetMessagingTimeout(AXUIElementRef e, float t)
{
    assert(e && t < .05);
    return no_ax ? -1 : 0;
}
CFMachPortRef CGEventTapCreate(unsigned a, unsigned b, unsigned c, CGEventMask m,
                               CGEventRef (*callback)(CGEventTapProxy, CGEventType, CGEventRef, void *),
                               void *z)
{
    assert(a == 1 && !b && !c && m == 70 && callback == mouse && !z);
    return no_tap ? NULL : (void *)"tap";
}
CFRunLoopSourceRef CFMachPortCreateRunLoopSource(void *p, CFMachPortRef m, long n)
{
    assert(!p && m && !n);
    return no_source ? NULL : m;
}
void *CFRunLoopGetCurrent(void) { return (void *)"loop"; }
void CFRunLoopAddSource(void *p, CFRunLoopSourceRef r, CFStringRef m) { assert(p && r && m); }

typedef struct {
    CGPoint p;
    CGEventFlags flags;
    int clicks;
} E;
static Bounds rect, button;
static const char *hit;
static int taps, sets;
static bool mismatch;
static CGPoint setto;
static const void *item = "item", *win = "win", *axClose = "close";
unsigned char CFEqual(CFTypeRef a, CFTypeRef b) { return strcmp(a, b) == 0; }
CFTypeRef CFRetain(CFTypeRef p) { return p; }
void CFRelease(CFTypeRef p) { assert(p); }
unsigned long CFGetTypeID(CFTypeRef p)
{
    (void)p;
    return 1;
}
unsigned long AXValueGetTypeID(void) { return 1; }
AXError AXUIElementCopyElementAtPosition(AXUIElementRef e, float x, float y, AXUIElementRef *o)
{
    (void)e;
    (void)x;
    (void)y;
    if (!hit)
        return -1;
    *o = strcmp(hit, "AXWindow") == 0 ? win : item;
    return 0;
}
AXError AXUIElementCopyAttributeValue(AXUIElementRef elem, CFStringRef attr, CFTypeRef *o)
{
    Bounds *b = elem == axClose ? &button : &rect;
    if (!strcmp(attr, "AXPosition"))
        *o = &b->x;
    else if (!strcmp(attr, "AXSize"))
        *o = &b->width;
    else if (!strcmp(attr, "AXRole"))
        *o = hit;
    else if (!strcmp(attr, "AXSubrole"))
        *o = mismatch ? "AXDialog" : "AXStandardWindow";
    else if (!strcmp(attr, "AXWindow"))
        *o = win;
    else if (!strcmp(attr, "AXCloseButton"))
        *o = axClose;
    else
        return -1;
    return 0;
}
static bool actionable, readOnly;
long CFArrayGetCount(CFArrayRef a)
{
    assert(a);
    return actionable;
}
AXError AXUIElementCopyActionNames(AXUIElementRef e, CFArrayRef *a)
{
    *a = e;
    return 0;
}
AXError AXUIElementIsAttributeSettable(AXUIElementRef e, CFStringRef a, Boolean *w)
{
    assert(e && a);
    *w = !readOnly;
    return 0;
}
static bool failSet;
AXError AXUIElementSetAttributeValue(AXUIElementRef elem, CFStringRef n, CFTypeRef value)
{
    assert(elem == win && !strcmp(n, "AXPosition"));
    setto = *(const CGPoint *)value;
    sets++;
    return failSet ? -1 : 0;
}
bool AXValueGetValue(AXValueRef ref, unsigned t, void *o)
{
    (void)t;
    memcpy(o, ref, sizeof(CGPoint));
    return true;
}
AXValueRef AXValueCreate(unsigned t, const void *p)
{
    assert(t == 1);
    return p;
}
CGEventFlags CGEventGetFlags(CGEventRef p) { return ((E *)p)->flags; }

CGPoint CGEventGetLocation(CGEventRef p) { return ((E *)p)->p; }
long long CGEventGetIntegerValueField(CGEventRef p, unsigned k)
{
    assert(k == 1);
    return ((E *)p)->clicks;
}
void CGEventTapEnable(CFMachPortRef which, bool on)
{
    (void)which;
    assert(on);
    taps++;
}

static int checks;
static void event(unsigned type, int x, int y, unsigned mods, int clicks, bool consumed)
{
    E e = {{x, y}, mods, clicks};
    int previous = changes;
    CGEventRef out = mouse(NULL, type, &e, NULL);
    assert(out == (consumed ? NULL : &e));
    assert(e.flags == mods);
    assert(changes - previous == consumed);
    ++checks;
}
static void reset(const char *name)
{
    reset_drag();
    rect = (Bounds){110, 56, 780, 462};
    button = (Bounds){130, 72, 12, 12};
    mismatch = false;
    hit = name;
    failSet = false;
    actionable = false;
    readOnly = false;
}
int main(void)
{
    // Initialization, partial setup failures, revocation, and re-enabling.
    trust = false;
    assert(WeimsDragStart(false) == WeimsDragNeedsAccess && !prompts && !WeimsDragRunning());
    assert(WeimsDragStart(true) == WeimsDragNeedsAccess && prompts == 1);
    trust = true;
    no_ax = true;
    assert(WeimsDragStart(false) == WeimsDragAXError && !system_wide);
    no_ax = false;
    no_tap = true;
    assert(WeimsDragStart(false) == WeimsDragTapError && !system_wide);
    no_tap = false;
    no_source = true;
    assert(WeimsDragStart(false) == WeimsDragTapError && invalid == 1 && !system_wide);
    no_source = false;
    assert(WeimsDragStart(false) == 0 && WeimsDragRunning() && taps == 1);
    assert(WeimsDragStart(true) == 0 && taps == 1);
    trust = false;
    assert(!WeimsDragRunning());
    WeimsDragStop();
    WeimsDragStop();
    assert(!tap && !source && !system_wide && invalid == 2 && removed == 1);
    trust = true;
    assert(WeimsDragStart(false) == 0 && taps == 2 && WeimsDragRunning());
    taps = 0;
    // A control under the first press never becomes a drag target.
    const char *controls[] = {"AXButton",     "AXTextField",   "AXImage",       "AXOutline",
                              "AXRow",        "AXStaticText",  "AXTabGroup",    "AXScrollBar",
                              "AXSplitter",   "AXLink",        "AXGrowArea",    "AXTextArea",
                              "AXMenuButton", "AXRadioButton", "AXPopUpButton", NULL};
    for (size_t i = 0; i < sizeof controls / sizeof controls[0]; ++i) {
        reset(controls[i]);
        event(kCGEventLeftMouseDown, 400, 79, 0, 1, false);
        rect.x += 5;
        event(kCGEventLeftMouseDragged, 408, 79, 0, 1, false);
        event(kCGEventLeftMouseUp, 408, 79, 0, 1, false);
    }
    {
        // An actionable spacer and a fixed window do not bypass native input.
        reset("AXSpacer");
        actionable = true;
        event(kCGEventLeftMouseDown, 400, 79, 0, 1, false);
        event(kCGEventLeftMouseDragged, 408, 79, 0, 1, false);
        event(kCGEventLeftMouseUp, 408, 79, 0, 1, false);
        reset("AXToolbar");
        readOnly = true;
        event(kCGEventLeftMouseDown, 400, 79, 0, 1, false);
        event(kCGEventLeftMouseDragged, 408, 79, 0, 1, false);
        event(kCGEventLeftMouseUp, 408, 79, 0, 1, false);
        // A hit on the window itself requires evidence of native movement.
        reset("AXWindow");
        event(kCGEventLeftMouseDown, 400, 79, 0, 1, false);
        event(kCGEventLeftMouseDragged, 401, 79, 0, 1, false);
        event(kCGEventLeftMouseDragged, 404, 79, 0, 1, false);
        rect.x += 2;
        event(kCGEventLeftMouseDragged, 406, 79, 0, 1, true);
        event(kCGEventLeftMouseDragged, 420, 89, 0, 1, true);
        assert(setto.x == 130 && setto.y == 66);
        event(kCGEventLeftMouseUp, 420, 89, 0, 1, false);
        event(kCGEventLeftMouseDragged, 422, 89, 0, 1, false);
        reset("AXToolbar");
        event(kCGEventLeftMouseDown, 400, 79, 0, 2, false);
        rect.x++;
        event(kCGEventLeftMouseDragged, 420, 79, 0, 2, false);
        reset("AXGroup");
        event(kCGEventLeftMouseDown, 400, 79, 0, 1, false);
        event(kCGEventLeftMouseDragged, 401, 79, 0, 1, false);
        rect.x++;
        rect.width--;
        event(kCGEventLeftMouseDragged, 423, 79, 0, 1, false);
        reset("AXWindow");
        event(kCGEventLeftMouseDown, 111, 79, 0, 1, false);
        rect.x += 5;
        event(kCGEventLeftMouseDragged, 118, 79, 0, 1, false);
        reset("AXToolbar");
        event(kCGEventLeftMouseDown, 400, 57, 0, 1, false);
        rect.x += 5;
        event(kCGEventLeftMouseDragged, 408, 57, 0, 1, false);
        reset("AXToolbar");
        mismatch = true;
        event(kCGEventLeftMouseDown, 400, 79, 0, 1, false);
        rect.x += 4;
        event(kCGEventLeftMouseDragged, 407, 79, 0, 1, false);
        reset("AXToolbar");
        event(kCGEventLeftMouseDown, 400, 79, 0, 1, false);
        event(kCGEventLeftMouseDragged, 401, 79, 0, 1, false);
        rect.x += 5;
        event(kCGEventLeftMouseDragged, 410, 79, 0, 1, true);
        event(kCGEventTapDisabledByTimeout, 0, 0, 0, 0, false);
        event(kCGEventLeftMouseDragged, 420, 79, 0, 1, false);
        // Modifiers held before or pressed during the drag must pass through.
        unsigned keys[] = {kCGEventFlagMaskShift, kCGEventFlagMaskControl, kCGEventFlagMaskAlternate,
                           kCGEventFlagMaskCommand, kCGEventFlagMaskSecondaryFn};
        for (int i = 0; i < 5; i++) {
            reset("AXWindow");
            event(kCGEventLeftMouseDown, 400, 79, keys[i], 1, false);
            rect.x += 4;
            event(kCGEventLeftMouseDragged, 407, 79, 0, 1, false);
            reset("AXWindow");
            event(kCGEventLeftMouseDown, 400, 79, 0, 1, false);
            event(kCGEventLeftMouseDragged, 401, 79, 0, 1, false);
            rect.x += 5;
            event(kCGEventLeftMouseDragged, 410, 79, 0, 1, true);
            event(kCGEventLeftMouseDragged, 420, 79, keys[i], 1, false);
            event(kCGEventLeftMouseDragged, 430, 79, 0, 1, false);
        }
    }
    // Bare spacers and toolbar space can escape a snap immediately.
    reset("AXSpacer");
    event(kCGEventLeftMouseDown, 400, 79, 0, 1, false);
    event(kCGEventLeftMouseDragged, 403, 79, 0, 1, true);
    event(kCGEventLeftMouseUp, 403, 79, 0, 1, false);
    reset("AXToolbar");
    event(kCGEventLeftMouseDown, 400, 79, 0, 1, false);
    event(kCGEventLeftMouseDragged, 403, 79, 0, 1, true);
    event(kCGEventLeftMouseUp, 403, 79, 0, 1, false);
    reset("AXUnknown");
    event(kCGEventLeftMouseDown, 400, 79, 0, 1, false);
    event(kCGEventLeftMouseDragged, 410, 79, 0, 1, false);
    event(kCGEventLeftMouseUp, 410, 79, 0, 1, false);
    // A rejected position update must return the original event.
    reset("AXWindow");
    failSet = true;
    event(kCGEventLeftMouseDown, 400, 79, 0, 1, false);
    event(kCGEventLeftMouseDragged, 401, 79, 0, 1, false);
    rect.x += 2;
    event(kCGEventLeftMouseDragged, 404, 79, 0, 1, false);
    assert(taps == 1 && changes == 10 && sets == 11 && failures == 2);
    WeimsDragStop();
    assert(!target && !active && !pending && removed == 2 && invalid == 3);
    printf("ok %d events, %d adjustments, %d position calls, %d timeout recoveries\n", checks, changes,
           sets, taps);
    return 0;
}
