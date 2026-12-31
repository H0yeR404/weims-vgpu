// SPDX-License-Identifier: GPL-2.0-or-later
#pragma once
// Only the ApplicationServices calls used by the in-process drag callback.
#include <stddef.h>
#include <stdbool.h>
typedef struct {
    double x, y;
} CGPoint;
typedef struct {
    double width, height;
} CGSize;
typedef void *CGEventRef, *CFMachPortRef, *CFRunLoopSourceRef, *CGEventTapProxy;
typedef const void *CFStringRef, *CFTypeRef, *AXUIElementRef, *AXValueRef, *CFDictionaryRef;
typedef const void *CFArrayRef;
typedef unsigned char Boolean;
extern long CFArrayGetCount(CFArrayRef);
extern int AXUIElementCopyActionNames(AXUIElementRef, CFArrayRef *);
extern int AXUIElementIsAttributeSettable(AXUIElementRef, CFStringRef, Boolean *);
typedef unsigned CGEventType;
typedef int AXError;
typedef unsigned long long CGEventFlags, CGEventMask;
extern CFStringRef const kAXTrustedCheckOptionPrompt, kCFRunLoopCommonModes;
extern const void *const kCFBooleanTrue;
extern const char kCFTypeDictionaryKeyCallBacks, kCFTypeDictionaryValueCallBacks;
extern CFDictionaryRef CFDictionaryCreate(void *, const void **, const void **, long, const void *,
                                          const void *);
extern unsigned char CFEqual(CFTypeRef, CFTypeRef);
extern CFTypeRef CFRetain(CFTypeRef);
extern void CFRelease(CFTypeRef);
extern unsigned long CFGetTypeID(CFTypeRef), AXValueGetTypeID(void);
extern CFRunLoopSourceRef CFMachPortCreateRunLoopSource(void *, CFMachPortRef, long);
extern void *CFRunLoopGetCurrent(void);
extern void CFRunLoopAddSource(void *, CFRunLoopSourceRef, CFStringRef);
#define CFSTR(a) (a)
enum { kAXErrorSuccess = 0, kAXValueCGPointType = 1, kAXValueCGSizeType = 2 };
extern AXUIElementRef AXUIElementCreateSystemWide(void);
extern unsigned char AXIsProcessTrusted(void), AXIsProcessTrustedWithOptions(CFDictionaryRef);
extern AXError AXUIElementSetMessagingTimeout(AXUIElementRef, float);
extern AXError AXUIElementCopyElementAtPosition(AXUIElementRef, float, float, AXUIElementRef *);
extern AXError AXUIElementCopyAttributeValue(AXUIElementRef, CFStringRef, CFTypeRef *);
extern AXError AXUIElementSetAttributeValue(AXUIElementRef, CFStringRef, CFTypeRef);
extern bool AXValueGetValue(AXValueRef, unsigned, void *);
extern AXValueRef AXValueCreate(unsigned, const void *);
#define CGEventMaskBit(v) (1ULL << (v))
enum {
    kCGEventLeftMouseDown = 1,
    kCGEventLeftMouseUp = 2,
    kCGEventLeftMouseDragged = 6,
    kCGMouseEventClickState = 1,
    kCGSessionEventTap = 1,
    kCGHeadInsertEventTap = 0,
    kCGEventTapOptionDefault = 0,
    kCGEventTapDisabledByTimeout = 0xfffffffeU,
    kCGEventTapDisabledByUserInput = 0xffffffffU,
    kCGEventFlagMaskShift = 1 << 17,
    kCGEventFlagMaskControl = 1 << 18,
    kCGEventFlagMaskAlternate = 1 << 19,
    kCGEventFlagMaskCommand = 1 << 20,
    kCGEventFlagMaskSecondaryFn = 1 << 23
};
extern CGEventFlags CGEventGetFlags(CGEventRef);
extern CGPoint CGEventGetLocation(CGEventRef);
extern long long CGEventGetIntegerValueField(CGEventRef, unsigned);
extern CFMachPortRef CGEventTapCreate(unsigned, unsigned, unsigned, CGEventMask,
                                      CGEventRef (*)(CGEventTapProxy, CGEventType, CGEventRef, void *),
                                      void *);
extern void CGEventTapEnable(CFMachPortRef, bool);

extern void CFMachPortInvalidate(CFMachPortRef);
extern bool CGEventTapIsEnabled(CFMachPortRef);
extern void CFRunLoopRemoveSource(void *, CFRunLoopSourceRef, CFStringRef);
