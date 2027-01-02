/* SPDX-License-Identifier: GPL-2.0-or-later */
/* Host-only gate fixture. One writer calls leave after each 256-page pass.
 * No WHP entry points, no guest clock, no physical device access here. */
#include "qemu/osdep.h"
#include "system/guest-clock.h"
#include "system/vcpu-gate.h"

static VcpuGateSlot writer;

__declspec(dllexport) void gate_init(void);
__declspec(dllexport) void writer_add(void);
__declspec(dllexport) void writer_enter(void);
__declspec(dllexport) void writer_leave(void);
__declspec(dllexport) void writer_remove(void);
__declspec(dllexport) bool gate_hold(void);
__declspec(dllexport) bool gate_release(void);

bool qemu_guest_sets_clock(void)
{
    return false;
}

static void kick(void *opaque)
{
    /* The writer exits by itself at the end of its bounded pass. */
}

__declspec(dllexport) void gate_init(void)
{
    vcpu_gate_init(kick);
}

__declspec(dllexport) void writer_add(void)
{
    vcpu_gate_add(&writer, &writer);
}

__declspec(dllexport) void writer_enter(void)
{
    vcpu_gate_enter(&writer);
}

__declspec(dllexport) void writer_leave(void)
{
    vcpu_gate_leave(&writer);
}

__declspec(dllexport) void writer_remove(void)
{
    vcpu_gate_remove(&writer);
}

__declspec(dllexport) bool gate_hold(void)
{
    return vcpu_gate_hold();
}

__declspec(dllexport) bool gate_release(void)
{
    return vcpu_gate_release();
}
