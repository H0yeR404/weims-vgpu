/*
 * SPDX-License-Identifier: GPL-2.0-or-later
 * Standalone checks for the patched runtime. No QEMU or window is started.
 * --descriptor uses the host's HID layout to build synthetic reports in
 * memory. It does not open a device, read input or send input to Windows.
 */
#include <stdio.h>
#include <stdlib.h>
#include "trackpad-hid.h"
#include "trackpad-ptp.h"

static unsigned checks;
#define CHECK(test) do { \
    if (!(test)) { \
        fprintf(stderr, "FAIL line %d: %s\n", __LINE__, #test); \
        exit(1); \
    } \
    checks++; \
} while (0)

static void features(void)
{
    PadHid h = { .selected = 0x99 };
    uint8_t b[96];
    uint8_t select[] = { 1, 0xdb }, mode[] = { 2, 1 };
    uint8_t cfg[] = { 0x99, 0xaa, 0xbb };
    uint8_t actuator[] = { 0x22, 1, 2, 3 };

    CHECK(sizeof(pad_properties) == 75);
    CHECK(pad_get_feature(&h, 1, 1, b, sizeof(b)) == 5);
    CHECK(b[0] == 1 && b[1] == 0x99 && b[2] == 0 && b[3] == 2 && !b[4]);
    CHECK(pad_set_feature(&h, 1, 1, select, sizeof(select)));
    CHECK(pad_get_feature(&h, 1, 1, b, sizeof(b)) == 5 && b[3] == 75);
    CHECK(pad_get_feature(&h, 1, 0xdb, b, sizeof(b)) == 76);
    CHECK(b[0] == 0xdb && b[1] == 1 && b[4] == 0xd1 && b[71] == 0x7f);
    CHECK(pad_get_feature(&h, 1, 0xd9, b, sizeof(b)) == 17);
    CHECK(b[1] + (b[2] << 8) == 15600);
    memset(b, 0xcc, sizeof(b));
    CHECK(pad_get_feature(&h, 1, 0xdb, b, 2) == 2 && b[2] == 0xcc);
    CHECK(!pad_get_feature(&h, 1, 0xdb, b, 0));
    CHECK(!pad_get_feature(&h, 1, 0xee, b, sizeof(b)));
    CHECK(!pad_get_feature(&h, 2, 0xdb, b, sizeof(b)));
    CHECK(!pad_set_feature(&h, 1, 2, mode, 1) && !h.mode);
    CHECK(!pad_set_feature(&h, 1, 2, cfg, sizeof(cfg)) && !h.mode);
    CHECK(pad_set_feature(&h, 1, 2, mode, sizeof(mode)) && h.mode);
    CHECK(pad_get_feature(&h, 1, 2, b, sizeof(b)) == 2 && b[1] == 1);
    mode[1] = 0;
    CHECK(pad_set_feature(&h, 1, 2, mode, sizeof(mode)) && !h.mode);
    CHECK(pad_set_feature(&h, 1, 0x99, cfg, sizeof(cfg)));
    CHECK(pad_get_feature(&h, 1, 0x99, b, sizeof(b)) == sizeof(cfg));
    CHECK(!memcmp(b, cfg, sizeof(cfg)));
    CHECK(pad_set_feature(&h, 2, 0x22, actuator, sizeof(actuator)));
    CHECK(pad_get_feature(&h, 2, 0x22, b, sizeof(b)) == sizeof(actuator));
    CHECK(!memcmp(b, actuator, sizeof(actuator)));
    CHECK(!pad_set_feature(&h, 2, 0x22, b, sizeof(b)));
    CHECK(!pad_set_feature(&h, 2, 0x25, actuator, sizeof(actuator)));
}

static int signed13(unsigned n)
{
    return (int)((n & 8191) ^ 4096) - 4096;
}

static void point(const PadReport *r, unsigned i, PadContact c,
                  unsigned id, unsigned state)
{
    const uint8_t *p = r->bytes + 12 + 9 * i;
    CHECK(12 + 9 * (i + 1) <= r->len && r->len <= 64);
    CHECK(signed13(p[0] + (p[1] << 8)) == c.x);
    CHECK(-signed13((p[1] >> 5) + (p[2] << 3) + (p[3] << 11)) == c.y);
    CHECK((p[3] & 0xe0) == state && (p[8] & 15) == id);
    CHECK(p[7] == (state == PAD_END ? 0 : c.pressure));
}

static void stream(void)
{
    PadStream s = { 0 };
    PadReport r;
    PadContact a = { 400, -3678, 2587, 30 }, b = { 0, 3934, -2478, 18 };
    PadFrame f = { .count = 2, .ms = 100, .tip = { a, b } };

    CHECK(!pad_pop(&s, &r));
    pad_push(&s, &f);
    CHECK(pad_pop(&s, &r) && r.len == 30 && !s.count);
    CHECK(r.bytes[0] == 2 && r.bytes[7] == 1 && r.bytes[8] == 0x31);
    CHECK(r.bytes[9] == 0x24 && r.bytes[10] == 3 && !r.bytes[11]);
    point(&r, 0, a, 1, PAD_START);
    point(&r, 1, b, 2, PAD_START);
    /* Rotate, pinch, and reverse the order Windows uses for the slots. */
    a.x = -300; a.y = -800;
    b.x = 0; b.y = 150;
    f.tip[0] = b; f.tip[1] = a; f.button = true;
    pad_push(&s, &f);
    CHECK(pad_pop(&s, &r) && r.bytes[1] && r.bytes[9] == 0x2c);
    point(&r, 0, a, 1, PAD_DOWN);
    point(&r, 1, b, 2, PAD_DOWN);
    f.count = 1;
    pad_push(&s, &f);
    CHECK(pad_pop(&s, &r) && r.len == 30 && !s.count);
    point(&r, 0, a, 1, PAD_END);
    point(&r, 1, b, 2, PAD_DOWN);
    f.count = 0;
    pad_push(&s, &f);
    CHECK(pad_pop(&s, &r) && !r.bytes[1]);
    point(&r, 0, b, 2, PAD_END);
    CHECK(pad_pop(&s, &r) && r.len == 12 && !r.bytes[7] && !s.active);
    CHECK(!pad_pop(&s, &r));
    for (unsigned n = 2; n <= PAD_FINGERS; n++) {
        f = (PadFrame) { .count = n, .ms = UINT32_MAX - 2, .button = true };
        for (unsigned i = 0; i < n; i++) {
            f.tip[i] = (PadContact) { i, (int)i * 200 - 500, 200, 22 };
        }
        pad_push(&s, &f);
        CHECK(pad_pop(&s, &r) && r.len == 12 + n * 9);
        for (unsigned i = 0; i < n; i++) {
            point(&r, i, f.tip[i], i + 1, PAD_START);
            f.tip[i].id += 10;
        }
        f.ms = 2;
        pad_push(&s, &f);
        CHECK(pad_pop(&s, &r) && !r.bytes[1]);
        CHECK(pad_pop(&s, &r) && r.len == 12 + n * 9);
        for (unsigned i = 0; i < n; i++) {
            point(&r, i, f.tip[i], i + 1, PAD_START);
        }
        /* A focus change discards undelivered motion and releases all tips. */
        pad_push(&s, &f);
        pad_cancel(&s, 32);
        CHECK(!s.active && pad_pop(&s, &r) && !r.bytes[1]);
        for (unsigned i = 0; i < n; i++) {
            point(&r, i, f.tip[i], i + 1, PAD_END);
        }
        CHECK(pad_pop(&s, &r) && !r.bytes[1] && !r.bytes[7] && !s.count);
    }
    for (unsigned i = 0; i < 500; i++) {
        f.ms++;
        pad_push(&s, &f);
        if (s.count > PAD_REPORTS) {
            CHECK(false);
        }
    }
    pad_cancel(&s, f.ms);
    /* None of the queued contacts reached USB, so only neutral is due. */
    CHECK(s.count == 1 && !s.active);
    f.count = PAD_FINGERS + 1;
    pad_push(&s, &f);
    CHECK(!s.active && s.count == 1);
}

static unsigned role(const PadReport *r, unsigned i)
{
    return (r->bytes[PAD_HEADER + i * PAD_POINT + 3] >> 2) & 7;
}

static void cancelled_reports(void)
{
    const PadFrame start = { .count = 3, .ms = 110, .button = true,
        .tip = { { 7, -180, 25, 120 }, { 1, 150, -95, 120 }, { 4, 230, 91, 120 } } };
    PadReport r, first;
    for (unsigned left = 0; left <= start.count; left++) {
        PadStream s = { 0 };
        PadFrame f = start;
        pad_push(&s, &f);
        CHECK(pad_pop(&s, &first));
        f.tip[0].x += 500;
        f.count = left;
        f.button = false;
        pad_push(&s, &f);
        pad_cancel(&s, 120);
        pad_cancel(&s, 121);
        CHECK(pad_pop(&s, &r) && r.len == first.len && !r.bytes[1]);
        for (unsigned i = 0; i < start.count; i++) {
            point(&r, i, start.tip[i], i + 1, PAD_END);
            CHECK(role(&r, i) == role(&first, i));
        }
        pad_cancel(&s, 122);
        CHECK(pad_pop(&s, &r) && r.len == PAD_HEADER && !s.count);
    }

    /* React to what the guest saw, even between a release and slot reuse. */
    PadStream s = { 0 };
    PadFrame f = start;
    pad_push(&s, &f);
    pad_complete(&s, PAD_HEADER);
    CHECK(s.count == 1 && pad_peek(&s)->len == PAD_HEADER + 3 * PAD_POINT);
    pad_cancel(&s, 111);
    CHECK(pad_pop(&s, &r) && r.len == PAD_HEADER && !s.count);
    pad_push(&s, &f);
    CHECK(pad_pop(&s, &first));
    f.tip[0].id = 99;
    pad_push(&s, &f);
    pad_complete(&s, PAD_HEADER + PAD_POINT);
    CHECK(s.count == 2);
    CHECK(pad_pop(&s, &r) && s.count == 1);
    point(&r, 0, start.tip[0], 1, PAD_END);
    pad_cancel(&s, 125);
    CHECK(pad_pop(&s, &r) && r.len == PAD_HEADER + 2 * PAD_POINT);
    point(&r, 0, start.tip[1], 2, PAD_END);
    point(&r, 1, start.tip[2], 3, PAD_END);
    CHECK(pad_pop(&s, &r) && r.len == PAD_HEADER && !s.count);

    pad_push(&s, &start);
    CHECK(pad_pop(&s, &first));
    f = start;
    f.count = 2;
    for (unsigned i = 0; i < PAD_REPORTS; i++) {
        f.ms++;
        pad_push(&s, &f);
    }
    CHECK(pad_pop(&s, &r) && r.len == first.len && !r.bytes[1]);
    for (unsigned i = 0; i < start.count; i++) {
        point(&r, i, start.tip[i], i + 1, PAD_END);
    }
    CHECK(pad_pop(&s, &r) && r.len == PAD_HEADER);
    CHECK(pad_pop(&s, &r));
    point(&r, 0, start.tip[0], 1, PAD_START);
}

/* macOS can expose concurrent touches to AppKit without recognizing
 * gestures when every contact is reported as finger type zero. */
static void fingers(void)
{
    PadStream s = { 0 };
    PadReport r;
    PadFrame f = { .count = 2, .ms = 100,
        .tip = { { 20, -900, -800, 16 }, { 3, 900, -750, 16 },
                 { 6, 1700, -500, 16 }, { 5, -2000, 1500, 16 },
                 { 0, 2600, -300, 16 } } };

    pad_push(&s, &f);
    CHECK(pad_pop(&s, &r));
    CHECK(role(&r, 0) == 2 && role(&r, 1) == 3);
    PadContact tmp = f.tip[0];
    f.tip[0] = f.tip[1];
    f.tip[1] = tmp;
    f.tip[0].x = -1000;
    f.tip[1].x = 1050;
    f.count = 3;
    pad_push(&s, &f);
    CHECK(pad_pop(&s, &r));
    point(&r, 0, f.tip[1], 1, PAD_DOWN);
    CHECK(role(&r, 0) == 2 && role(&r, 1) == 3 && role(&r, 2) == 4);
    f.count = 4;
    pad_push(&s, &f);
    CHECK(pad_pop(&s, &r) && role(&r, 3) == 1);
    f.tip[3].y = -1700;
    f.tip[0].y = 1700;
    pad_push(&s, &f);
    CHECK(pad_pop(&s, &r) && role(&r, 3) == 1 && role(&r, 1) == 3);
    f.count = 5;
    pad_push(&s, &f);
    CHECK(pad_pop(&s, &r) && role(&r, 3) == 1 && role(&r, 4) == 5);
    f.count = 0;
    pad_push(&s, &f);
    CHECK(pad_pop(&s, &r) && role(&r, 3) == 1 && role(&r, 4) == 5);
    CHECK(pad_pop(&s, &r) && r.len == PAD_HEADER);
    /* Four adjacent fingers are a swipe. A subsequent fifth tip
     * must not cause duplicate roles, even when an old tip is lowest. */
    f.count = 4;
    for (unsigned i = 0; i < 5; i++) {
        f.tip[i].y = i == 2 ? 150 : 0;
    }
    pad_push(&s, &f);
    CHECK(pad_pop(&s, &r));
    CHECK(role(&r, 0) == 2 && role(&r, 1) == 3 &&
          role(&r, 2) == 4 && role(&r, 3) == 5);
    f.count = 5;
    pad_push(&s, &f);
    CHECK(pad_pop(&s, &r) && role(&r, 2) == 1 && role(&r, 4) == 4);
    pad_cancel(&s, 125);
    CHECK(pad_pop(&s, &r) && role(&r, 2) == 1 && role(&r, 4) == 4);
}

static void routing(void)
{
    PadRoute r = { 0 };
    PadFrame f = { .count = 1, .ms = 1000 };

    CHECK(!pad_route_frame(&r, &f));
    CHECK(!pad_route_mouse(&r, true, WM_MOUSEMOVE, f.ms));
    CHECK(!pad_route_mouse(&r, true, WM_LBUTTONDOWN, f.ms));
    f.count = 2;
    CHECK(!pad_route_frame(&r, &f) && !r.active);
    CHECK(!pad_route_mouse(&r, true, WM_MOUSEMOVE, f.ms));
    CHECK(!pad_route_mouse(&r, true, WM_LBUTTONUP, f.ms));
    CHECK(pad_route_frame(&r, &f) && r.active);
    CHECK(!pad_route_mouse(&r, false, WM_MOUSEMOVE, f.ms));
    CHECK(!pad_route_mouse(&r, false, WM_MOUSEWHEEL, f.ms));
    CHECK(!pad_route_mouse(&r, false, WM_RBUTTONDOWN, f.ms));
    CHECK(pad_route_mouse(&r, true, WM_MOUSEMOVE, f.ms));
    CHECK(pad_route_mouse(&r, true, WM_MOUSEHWHEEL, f.ms));
    CHECK(pad_route_mouse(&r, true, WM_RBUTTONDOWN, f.ms));
    f.count = 1;
    CHECK(pad_route_frame(&r, &f) && r.active);
    f.count = 0;
    CHECK(pad_route_frame(&r, &f) && !r.active);
    CHECK(!pad_route_frame(&r, &f) && r.ended);
    CHECK(!pad_route_mouse(&r, true, WM_MOUSEMOVE, f.ms + 1));
    CHECK(pad_route_mouse(&r, true, WM_LBUTTONDBLCLK, f.ms + 10));
    CHECK(!pad_route_mouse(&r, false, WM_LBUTTONUP, f.ms + 12));
    CHECK(pad_route_mouse(&r, true, WM_LBUTTONUP, f.ms + 20));
    CHECK(!pad_route_mouse(&r, true, WM_MOUSEWHEEL, f.ms + 180));
    CHECK(pad_route_mouse(&r, true, WM_RBUTTONUP, f.ms + 240));
    CHECK(!r.blocked && !r.ended);
    /* An immediate new one-finger tap cancels the delayed tap filter. */
    f.count = 4;
    CHECK(pad_route_frame(&r, &f));
    f.count = 0;
    f.ms = UINT32_MAX - 10;
    CHECK(pad_route_frame(&r, &f));
    CHECK(pad_route_mouse(&r, true, WM_MOUSEWHEEL, 5));
    f.count = 1;
    CHECK(!pad_route_frame(&r, &f) && !r.ended);
    CHECK(!pad_route_mouse(&r, true, WM_LBUTTONDOWN, 15));
    CHECK(!pad_route_mouse(&r, true, WM_LBUTTONUP, 17));
}

static void held_click(void)
{
    for (unsigned mouse_first = 0; mouse_first < 2; mouse_first++) {
        PadRoute r = { 0 };
        PadFrame f = { .ms = 10, .count = 1, .button = true };
        CHECK(!pad_route_frame(&r, &f));
        if (mouse_first) {
            CHECK(!pad_route_mouse(&r, true, WM_LBUTTONDOWN, 11));
        }
        f.count = 2;
        CHECK(!pad_route_frame(&r, &f));
        if (!mouse_first) {
            CHECK(!pad_route_mouse(&r, true, WM_LBUTTONDOWN, 12));
        }
        CHECK(!pad_route_mouse(&r, false, WM_LBUTTONUP, 13));
        CHECK(!pad_route_frame(&r, &f));
        CHECK(!pad_route_mouse(&r, true, WM_MOUSEMOVE, 14));
        CHECK(!pad_route_mouse(&r, false, WM_MOUSEMOVE, 14));
        if (mouse_first) {
            CHECK(!pad_route_mouse(&r, true, WM_LBUTTONUP, 15));
            CHECK(!pad_route_frame(&r, &f));
        }
        f.button = false;
        if (!mouse_first) {
            CHECK(!pad_route_frame(&r, &f));
            CHECK(!pad_route_mouse(&r, true, WM_LBUTTONUP, 16));
        }
        CHECK(pad_route_frame(&r, &f));
        /* A fresh two-finger click stays on USB as fingers lift. */
        f.button = true;
        CHECK(pad_route_frame(&r, &f));
        CHECK(pad_route_mouse(&r, true, WM_RBUTTONDOWN, 20));
        f.count = 1;
        CHECK(pad_route_frame(&r, &f));
        CHECK(pad_route_mouse(&r, true, WM_MOUSEMOVE, 21));
        CHECK(!pad_route_mouse(&r, false, WM_RBUTTONUP, 22));
        CHECK(pad_route_mouse(&r, true, WM_RBUTTONUP, 23));
    }
}

static unsigned enumerations;
static PadSource devices;

static PadSource find_single(void)
{
    enumerations++;
    return devices;
}

static void device_changes(void)
{
    PadSource source = { 0 };
    int a, b;
    devices = (PadSource) { .single = &a, .checked = true };
    CHECK(pad_source(&source, &a, find_single) == &a && !enumerations);
    CHECK(pad_source(&source, NULL, find_single) == &a && enumerations == 1);
    CHECK(pad_source(&source, NULL, find_single) == &a && enumerations == 1);
    devices.single = NULL; /* A second pad with the same report length arrives. */
    CHECK(pad_source_changed(&source, GIDC_ARRIVAL));
    CHECK(!pad_source(&source, NULL, find_single) && enumerations == 2);
    CHECK(pad_source(&source, &b, find_single) == &b);
    CHECK(!pad_source(&source, NULL, find_single) && enumerations == 2);
    CHECK(pad_source_changed(&source, GIDC_REMOVAL));
    devices = (PadSource) { 0 }; /* List changed during enumeration. */
    CHECK(!pad_source(&source, NULL, find_single) && enumerations == 3);
    devices = (PadSource) { .single = &b, .checked = true };
    CHECK(pad_source(&source, NULL, find_single) == &b && enumerations == 4);
    /* A named packet from another device also invalidates uniqueness. */
    devices.single = NULL;
    CHECK(pad_source(&source, &a, find_single) == &a);
    CHECK(!pad_source(&source, NULL, find_single) && enumerations == 5);
}

static void descriptor_shape(void)
{
    PadDevice d = { 0 };
    HIDP_VALUE_CAPS values[7] = { 0 };
    const UCHAR page[] = { 13, 13, 13, 1, 1, 13, 13 };
    const UCHAR usage[] = { 0x54, 0x56, 0x51, 0x30, 0x31, 0x51, 0x51 };

    for (unsigned i = 0; i < 7; i++) {
        values[i].ReportID = i == 6 ? 2 : 1;
        values[i].UsagePage = page[i];
        values[i].NotRange.Usage = usage[i];
        values[i].LinkCollection = i == 2 ? 7 : 3;
        values[i].LogicalMax = 1000;
    }
    CHECK(pad_describe(&d, values, 7));
    CHECK(d.report == 1 && d.slots == 2 && d.link[0] == 3 && d.link[1] == 7);
    CHECK(pad_scale(d.x, 0, -3678, 3934) == -3678);
    CHECK(pad_scale(d.x, 99999, -3678, 3934) == 3934);
    CHECK(pad_scale(d.x, 500, -3678, 3934) == 128);
    CHECK(pad_scale((PadAxis){ -2000, 2000, 16 }, 64536, 0, 100) == 25);
    d = (PadDevice) { 0 };
    CHECK(!pad_describe(&d, values + 1, 6));
    d = (PadDevice) { 0 };
    CHECK(!pad_describe(&d, values, 4));
    values[5].LinkCollection = values[2].LinkCollection;
    d = (PadDevice) { 0 };
    CHECK(!pad_describe(&d, values, 7));
}

/* The descriptor is read-only. HidP_Set* only modifies the byte array. */
static void synthetic(PadDevice *d, char *bytes, int count, int tips,
                      int first_id, int confidence)
{
    CHECK(HidP_InitializeReportForID(HidP_Input, d->report, d->descriptor,
                                     bytes, d->length) == HIDP_STATUS_SUCCESS);
    CHECK(HidP_SetUsageValue(HidP_Input, 13, 0, 0x54, count, d->descriptor,
                             bytes, d->length) == HIDP_STATUS_SUCCESS);
    CHECK(HidP_SetUsageValue(HidP_Input, 13, 0, 0x56, 700, d->descriptor,
                             bytes, d->length) == HIDP_STATUS_SUCCESS);
    for (int i = 0; i < tips; i++) {
        USAGE buttons[] = { 0x42, 0x47 };
        ULONG n = confidence ? 2 : 1;
        USHORT k = d->link[i];
        CHECK(HidP_SetUsages(HidP_Input, 13, k, buttons, &n, d->descriptor,
                             bytes, d->length) == HIDP_STATUS_SUCCESS);
        CHECK(HidP_SetUsageValue(HidP_Input, 13, k, 0x51, i + first_id,
                                 d->descriptor, bytes, d->length) == HIDP_STATUS_SUCCESS);
        CHECK(HidP_SetUsageValue(HidP_Input, 1, k, 0x30, i ? d->x.max : d->x.min,
                                 d->descriptor, bytes, d->length) == HIDP_STATUS_SUCCESS);
        CHECK(HidP_SetUsageValue(HidP_Input, 1, k, 0x31, i ? d->y.min : d->y.max,
                                 d->descriptor, bytes, d->length) == HIDP_STATUS_SUCCESS);
    }
}

static void local_descriptor(void)
{
    UINT n = 0;
    CHECK(GetRawInputDeviceList(NULL, &n, sizeof(RAWINPUTDEVICELIST)) == 0);
    RAWINPUTDEVICELIST *list = calloc(n, sizeof(*list));
    CHECK(list && GetRawInputDeviceList(list, &n, sizeof(*list)) != UINT_MAX);
    HANDLE handle = NULL;
    for (unsigned i = 0; i < n; i++) {
        RID_DEVICE_INFO info = { .cbSize = sizeof(info) };
        UINT len = sizeof(info);
        if (list[i].dwType == RIM_TYPEHID &&
            GetRawInputDeviceInfoW(list[i].hDevice, RIDI_DEVICEINFO, &info, &len) != UINT_MAX &&
            info.hid.usUsagePage == 13 && info.hid.usUsage == 5) {
            handle = list[i].hDevice;
            break;
        }
    }
    free(list);
    CHECK(handle);
    UINT size = 0;
    CHECK(GetRawInputDeviceInfoW(handle, RIDI_PREPARSEDDATA, NULL, &size) == 0);
    PadDevice d = { .descriptor = malloc(size) };
    HIDP_CAPS caps;
    CHECK(d.descriptor && GetRawInputDeviceInfoW(handle, RIDI_PREPARSEDDATA, d.descriptor, &size) != UINT_MAX);
    CHECK(HidP_GetCaps(d.descriptor, &caps) == HIDP_STATUS_SUCCESS);
    USHORT count = caps.NumberInputValueCaps;
    HIDP_VALUE_CAPS *v = calloc(count, sizeof(*v));
    CHECK(v && HidP_GetValueCaps(HidP_Input, v, &count, d.descriptor) == HIDP_STATUS_SUCCESS);
    d.length = caps.InputReportByteLength;
    CHECK(pad_describe(&d, v, count));
    free(v);
    printf("PTP descriptor: %u slots per report, %u bytes\n", d.slots, d.length);
    PadScan scan = { 0 };
    char *b = calloc(d.length, 1);
    CHECK(b);
    for (unsigned fingers = 1; fingers <= d.slots; fingers++) {
        synthetic(&d, b, fingers, fingers, 0, 1);
        CHECK(pad_decode(&d, &scan, b, 1) == PAD_READY);
        CHECK(scan.frame.count == fingers);
        CHECK(scan.frame.tip[0].x == -3678 && scan.frame.tip[0].y == 2587);
        if (fingers > 1) {
            CHECK(scan.frame.tip[1].x == 3934 && scan.frame.tip[1].y == -2478);
        }
    }
    synthetic(&d, b, 1, 0, 0, 1);
    CHECK(pad_decode(&d, &scan, b, 2) == PAD_READY && !scan.frame.count);
    synthetic(&d, b, 1, 1, 0, 0);
    CHECK(pad_decode(&d, &scan, b, 3) == PAD_READY && !scan.frame.count);
    if (d.slots >= 2) {
        /* Exercise the surface button where the descriptor provides it.
         * HidP_SetUsages changes the memory buffer only. */
        USAGE click = 1;
        ULONG n = 1;
        synthetic(&d, b, 2, 2, 0, 1);
        if (HidP_SetUsages(HidP_Input, 9, 0, &click, &n, d.descriptor,
                           b, d.length) == HIDP_STATUS_SUCCESS) {
            PadRoute route = { 0 };
            PadStream s = { 0 };
            PadReport r;
            CHECK(pad_decode(&d, &scan, b, 3) == PAD_READY && scan.frame.button);
            CHECK(pad_route_frame(&route, &scan.frame));
            pad_push(&s, &scan.frame);
            CHECK(pad_pop(&s, &r) && r.bytes[1] == 1 && r.len == 30);
            CHECK(role(&r, 0) == 2 && role(&r, 1) == 3);
            if (d.pressure.max <= d.pressure.min) {
                CHECK(r.bytes[PAD_HEADER + 7] == 120);
                CHECK(r.bytes[PAD_HEADER + PAD_POINT + 7] == 120);
            }
            synthetic(&d, b, 2, 2, 0, 1);
            CHECK(pad_decode(&d, &scan, b, 4) == PAD_READY && !scan.frame.button);
            CHECK(pad_route_frame(&route, &scan.frame));
            pad_push(&s, &scan.frame);
            CHECK(pad_pop(&s, &r) && !r.bytes[1]);
            if (d.pressure.max <= d.pressure.min) {
                CHECK(r.bytes[PAD_HEADER + 7] == 16);
                CHECK(r.bytes[PAD_HEADER + PAD_POINT + 7] == 16);
            }
        }
    }
    /* Reuse a single collection for a hybrid report, including duplicate IDs. */
    d.slots = 1;
    synthetic(&d, b, 2, 1, 1, 1);
    CHECK(pad_decode(&d, &scan, b, 4) == PAD_MORE);
    synthetic(&d, b, 0, 1, 2, 1);
    CHECK(pad_decode(&d, &scan, b, 4) == PAD_READY && scan.frame.count == 2);
    synthetic(&d, b, 2, 1, 1, 1);
    CHECK(pad_decode(&d, &scan, b, 5) == PAD_MORE);
    synthetic(&d, b, 0, 1, 1, 1);
    CHECK(pad_decode(&d, &scan, b, 5) == PAD_BAD);
    free(b);
    free(d.descriptor);
}

int main(int argc, char **argv)
{
    features();
    held_click();
    cancelled_reports();
    stream();
    fingers();
    routing();
    device_changes();
    descriptor_shape();
    if (argc == 2 && !strcmp(argv[1], "--descriptor")) {
        local_descriptor();
    }
    printf("%u trackpad checks passed.\n", checks);
    return 0;
}
