/* SPDX-License-Identifier: GPL-2.0-or-later */
/* The same producer of shared interrupt words that QEMU's accelerator uses. */
#include "qemu/osdep.h"
/* Windows headers define far to nothing. Keep the ARM fault address
 * register in MonitorRegisters, including when referring to it below. */
#ifdef far
#undef far
#endif
#include "accel/rootstock/monitor_abi.h"
#include "accel/rootstock/lines.h"
#include "reims_graphics_wire.h"

static_assert(offsetof(MonitorRegisters, far) == 888, "FAR_EL1");

uint64_t arm_build_mp_affinity(int idx, uint8_t clustersz);
#include "affinity.inc"

uint64_t weims_mpidr(unsigned int cpu, bool linear);
bool weims_pulse(MonitorShared *s, unsigned int spi);
bool weims_line(MonitorShared *s, unsigned int spi, bool high);

uint64_t weims_mpidr(unsigned int cpu, bool linear)
{
    return linear ? cpu : arm_build_mp_affinity(cpu, GICV3_TARGETLIST_BITS);
}

bool weims_pulse(MonitorShared *s, unsigned int spi)
{
    return pulse_line(s->raised, spi);
}

bool weims_line(MonitorShared *s, unsigned int spi, bool high)
{
    return move_line(s->level, s->raised, spi, high);
}

/* Bus stand-in for the MMIO case from rootstock-all.c. No KVM handles,
 * WHP partition or QEMU machine. Transfers on this host are little endian. */
typedef struct TestBus {
    uint64_t at;
    uint64_t value;
    uint32_t count;
    uint32_t bytes;
    uint32_t write;
} TestBus;

typedef struct TestSpace {
    TestBus *bus;
} TestSpace;

static void address_space_rw(TestSpace *space, uint64_t at, int attrs,
                             uint8_t *data, unsigned int len, bool write)
{
    TestBus *bus = space->bus;

    if (len == 0 || len > sizeof(bus->value)) {
        abort();
    }
    bus->count++;
    bus->at = at;
    bus->bytes = len;
    bus->write = write;
    if (write) {
        bus->value = 0;
        memcpy(&bus->value, data, len);
    } else {
        memcpy(data, &bus->value, len);
    }
}

int weims_transfer(TestBus *bus, unsigned int bit, uint64_t at,
                   uint64_t *data, unsigned int len, bool write);
bool weims_wire(uint32_t magic, uint32_t version, uint32_t doorbell);

int weims_transfer(TestBus *bus, unsigned int bit, uint64_t at,
                   uint64_t *data, unsigned int len, bool write)
{
    struct {
        struct {
            uint64_t phys_addr;
            uint8_t *data;
            unsigned int len;
            bool is_write;
        } mmio;
    } exit_record = { { at, (uint8_t *)data, len, write } }, *run = &exit_record;
    struct {
        unsigned int low_bit;
    } accel = { bit }, *rs = &accel;
    TestSpace address_space_memory = { bus };
    enum { KVM_EXIT_MMIO = 6, MEMTXATTRS_UNSPECIFIED = 0 };

    switch (KVM_EXIT_MMIO) {
#include "mmio.inc"
    default:
        return -1;
    }
}

bool weims_wire(uint32_t magic, uint32_t version, uint32_t doorbell)
{
    return magic == RGFX_MAGIC && version == RGFX_VERSION &&
           doorbell == RGFX_REG_DOORBELL;
}
