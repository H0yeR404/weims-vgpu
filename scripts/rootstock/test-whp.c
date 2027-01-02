/* SPDX-License-Identifier: GPL-2.0-or-later */
/* QEMU's Windows helpers are compiled into this translation unit. There is no
 * partition constructor, dynamic loader or WHP import in this test. */
#include "qemu/osdep.h"
#include <winhvplatform.h>
#undef far
#include "qemu/bitops.h"
#include "qemu/bswap.h"
#include "qemu/lockable.h"
#include "qemu/units.h"
#include "monitor_abi.h"
#include "types.inc"

#define CHECK(c) do { if (!(c)) {                                         \
    fprintf(stderr, "%d: %s\n", __LINE__, #c); exit(1); } } while (0)
#define PASS(name) puts("PASS " #name)
#define MUST(name, ...) CHECK(whp.name(__VA_ARGS__) == S_OK)
#define EXCP_INTERRUPT 7
#define MEMTXATTRS_UNSPECIFIED 0
#define QEMU_FILE_TYPE_BIOS 0
#define error_report(...) (errors++)
#define error_setg(p, ...) (*(p) = (Error *)&invalid_image)

static struct {
    WHV_PARTITION_HANDLE partition;
    unsigned int low_bit;
    bool low_made[LOW_PIECES];
    uint64_t low_used, map_epoch;
    uint8_t *low, *image;
    size_t image_size;
    const char *monitor;
    QemuMutex slots_lock;
    GArray *slots;
} state, *rs = &state;

struct CPUState { unsigned int cpu_index; };
struct AccelCPUState {
    uint64_t again_rip, again_at, run_epoch;
    unsigned int agains;
    bool there;
};
static unsigned int errors, creates, deletes, kicked, pauses, resumes;
static unsigned int reads, writes, maps, unmaps, steps, calls;
static bool bad_map, bad_gpa, change_during_get;
static int address_space_memory;
static Error *invalid_image;
static Slot *find_slot(uint64_t at, uint64_t size);
static bool is_memory(uint64_t at, bool write, bool *rom);
static uint64_t rip, reg, location, value;
static uint8_t low[65536];

static void finish_log(void) {}
static void low_wanted(uint64_t at) { rs->low_made[at / LOW_PIECE] = true; }
static char *qemu_find_file(int kind, const char *name)
{
    return g_file_test(name, G_FILE_TEST_IS_REGULAR) ? g_strdup(name) : NULL;
}
static int monitor_call(AccelCPUState *a, unsigned int index, uint32_t call)
{
    calls++;
    return call;
}

static HRESULT create(WHV_PARTITION_HANDLE p, UINT32 n, UINT32 flags)
{
    CHECK(!flags && n < 4);
    creates++;
    return S_OK;
}
static HRESULT destroy(WHV_PARTITION_HANDLE p, UINT32 n)
{
    deletes++;
    return S_OK;
}
static HRESULT kick(WHV_PARTITION_HANDLE p, UINT32 n, UINT32 flags)
{
    kicked |= 1u << n;
    return S_OK;
}
static HRESULT pause_clock(WHV_PARTITION_HANDLE p)
{
    pauses++;
    return S_OK;
}
static HRESULT resume_clock(WHV_PARTITION_HANDLE p)
{
    resumes++;
    return S_OK;
}
static HRESULT get_regs(WHV_PARTITION_HANDLE p, UINT32 n,
                        const WHV_REGISTER_NAME *names, UINT32 len,
                        WHV_REGISTER_VALUE *data)
{
    CHECK(len == 2 && names[0] == WHvX64RegisterRip);
    data[0].Reg64 = rip;
    data[1].Reg64 = reg;
    if (change_during_get) {
        rs->map_epoch++;
    }
    return S_OK;
}
static HRESULT set_regs(WHV_PARTITION_HANDLE p, UINT32 n,
                        const WHV_REGISTER_NAME *names, UINT32 len,
                        const WHV_REGISTER_VALUE *data)
{
    unsigned int boot = 0;
    for (UINT32 i = 0; i < len; i++) {
        uint64_t v = data[i].Reg64;
        switch (names[i]) {
        case WHvX64RegisterRip: rip = v; break;
        case WHvX64RegisterCr3: CHECK(v == AT_TABLES); boot++; break;
        case WHvX64RegisterRsi: CHECK(v == n); boot++; break;
        case WHvX64RegisterRdi: CHECK(v == AT_BOOT); boot++; break;
        case WHvRegisterInternalActivityState: CHECK(!v); boot++; break;
        case WHvX64RegisterRax: reg = v; break;
        default: break;
        }
    }
    CHECK(len <= 2 || (boot == 4 && rip == AT_IMAGE));
    return S_OK;
}
static HRESULT translate(WHV_PARTITION_HANDLE p, UINT32 n,
                         WHV_GUEST_VIRTUAL_ADDRESS pc, WHV_TRANSLATE_GVA_FLAGS flags,
                         WHV_TRANSLATE_GVA_RESULT *result, WHV_GUEST_PHYSICAL_ADDRESS *at)
{
    CHECK(flags == WHvTranslateGvaFlagValidateExecute);
    steps++;
    result->ResultCode = WHvTranslateGvaResultSuccess;
    *at = bad_gpa ? pc + 1 : pc;
    return S_OK;
}
static HRESULT map(WHV_PARTITION_HANDLE p, void *host, uint64_t at, uint64_t len,
                   WHV_MAP_GPA_RANGE_FLAGS flags)
{
    CHECK(qemu_mutex_trylock(&rs->slots_lock) == 0);
    CHECK(!find_slot(at, len));
    qemu_mutex_unlock(&rs->slots_lock);
    CHECK(!(flags & WHvMapGpaRangeFlagWrite));
    maps++;
    return bad_map ? E_FAIL : S_OK;
}
static HRESULT unmap(WHV_PARTITION_HANDLE p, uint64_t at, uint64_t len)
{
    bool rom = false;
    CHECK(is_memory(at, true, &rom) && !rom);
    CHECK(!find_slot(at, len));
    unmaps++;
    return S_OK;
}
static void address_space_read(int *space, uint64_t at, int attr, uint8_t *data,
                               unsigned int len)
{
    CHECK(len <= 8);
    reads++;
    location = at;
    memcpy(data, &value, len);
}
static void address_space_write(int *space, uint64_t at, int attr,
                                const uint8_t *data, unsigned int len)
{
    CHECK(len <= 8);
    CHECK(qemu_mutex_trylock(&rs->slots_lock) == 0);
    qemu_mutex_unlock(&rs->slots_lock);
    writes++;
    location = at;
    value = 0;
    memcpy(&value, data, len);
}

#include "backend.inc"

static void piece(uint64_t at, uint64_t len, uint64_t from, void *opaque)
{
    unsigned int *index = opaque;
    CHECK(*index < 2 && len == 8 && from == *index * 8);
    CHECK(at == (*index ? 4 * GiB : (1ULL << rs->low_bit) + 4 * GiB - 8));
    (*index)++;
}

static void check_monitor(const char *name, bool expected)
{
    Error *err = NULL;
    rs->monitor = name;
    CHECK(load_monitor(&err) == expected);
    CHECK((err == NULL) == expected);
    g_clear_pointer(&rs->image, g_free);
}

static void test_io(AccelCPUState *a, uint64_t base)
{
    WHV_RUN_VP_EXIT_CONTEXT out = { .ExitReason = WHvRunVpExitReasonMemoryAccess };
    WHV_MEMORY_ACCESS_CONTEXT *mem = &out.MemoryAccess;
    const uint8_t code[][3] = {{0x88, 0}, {0x66, 0x89, 0}, {0x89, 0}, {0x48, 0x89, 0}};
    const uint64_t data = UINT64_C(0xc1d2e3f4a5b68798);
    a->run_epoch = rs->map_epoch;
    for (unsigned int i = 0; i < 4; i++) {
        unsigned int len = 1 << i;
        uint64_t mask = UINT64_MAX >> (64 - len * 8);
        unsigned int op = i & 1;
        mem->Gpa = base + 4 * GiB - 1;
        mem->InstructionByteCount = 2 + op;
        memcpy(mem->InstructionBytes, code[i], 3);
        mem->AccessInfo.AccessType = WHvMemoryAccessWrite;
        reg = data;
        rip = out.VpContext.Rip = 100;
        CHECK(!handle_exit(a, 0, &out));
        CHECK(location == 4 * GiB - 1 && writes == i + 1 && value == (data & mask));
        CHECK(reg == data && rip == 102 + op);
        mem->Gpa = 4 * GiB + 12;
        mem->AccessInfo.AccessType = WHvMemoryAccessRead;
        mem->InstructionBytes[op] += 2;
        out.VpContext.Rip = rip;
        reg = UINT64_MAX;
        CHECK(!handle_exit(a, 0, &out));
        CHECK(location == 4 * GiB + 12 && reads == i + 1 && rip == 104 + 2 * op);
        CHECK(reg == (value | (len < 4 ? ~mask : 0)));
    }
    PASS(all_four_widths);
    PASS(cross_4g_boundary);
    PASS(read_register_extension);

    mem->Gpa = base - 1;
    out.VpContext.Rip = rip;
    CHECK(handle_exit(a, 0, &out) < 0 && reads == 4);
    PASS(guest_end_overflow);
    mem->Gpa = base + 0x2000;
    mem->InstructionByteCount = 17;
    CHECK(handle_exit(a, 0, &out) < 0 && reads == 4);
    mem->InstructionByteCount = 1;
    CHECK(handle_exit(a, 0, &out) < 0 && reads == 4);
    PASS(bad_mov);
    mem->InstructionByteCount = 3;
    mem->AccessInfo.AccessType = WHvMemoryAccessWrite;
    CHECK(handle_exit(a, 0, &out) < 0 && writes == 4);
    PASS(wrong_direction);
    mem->InstructionBytes[1] = 0x89;
    rip++;
    CHECK(!handle_exit(a, 0, &out) && writes == 4);
    PASS(stale_rip);
    out.VpContext.Rip = rip;
    change_during_get = true;
    CHECK(!handle_exit(a, 0, &out) && writes == 4);
    change_during_get = false;
    CHECK(!handle_exit(a, 0, &out) && writes == 4);
    a->run_epoch = rs->map_epoch;
    CHECK(!handle_exit(a, 0, &out) && writes == 5);
    PASS(changing_mapping);
    mem->InstructionByteCount = 0;
    mem->Gpa = base + 0x1000;
    out.VpContext.Cs.Long = 1;
    out.VpContext.ExecutionState.EferLma = 1;
    rip = out.VpContext.Rip = 4095;
    memcpy(low + rip, code[3], 3);
    bad_gpa = true;
    CHECK(!handle_exit(a, 0, &out) && rip == 4095 && writes == 5);
    bad_gpa = false;
    PASS(rom_untrusted_translation);
    rs->low_made[0] = false;
    CHECK(!handle_exit(a, 0, &out) && rip == 4095 && writes == 5);
    rs->low_made[0] = true;
    PASS(rom_unavailable_page);
    steps = 0;
    CHECK(!handle_exit(a, 0, &out) && rip == 4098 && writes == 6 && steps == 2);
    PASS(rom_fetched_across_page);
    mem->AccessInfo.GpaUnmapped = 1;
    out.VpContext.Rip = rip;
    for (unsigned int i = 0; i < MAX_AGAINS; i++) {
        CHECK(!handle_exit(a, 0, &out));
    }
    CHECK(handle_exit(a, 0, &out) < 0 && writes == 6 && steps == 2);
    PASS(bounded_retry);
    out.ExitReason = WHvRunVpExitReasonCanceled;
    CHECK(handle_exit(a, 0, &out) == EXCP_INTERRUPT && writes == 6);
    PASS(cancelled_exit);
    memset(&out, 0, sizeof(out));
    out.ExitReason = WHvRunVpExitReasonX64IoPortAccess;
    out.IoPortAccess.PortNumber = MONITOR_PORT;
    out.IoPortAccess.AccessInfo.IsWrite = 1;
    out.IoPortAccess.AccessInfo.AccessSize = 4;
    out.IoPortAccess.Rax = 23;
    out.VpContext.InstructionLength = 2;
    CHECK(handle_exit(a, 0, &out) == 23 && calls == 1 && rip == 2);
    out.IoPortAccess.AccessInfo.StringOp = 1;
    CHECK(handle_exit(a, 0, &out) < 0 && calls == 1);
    PASS(monitor_port);
}

int main(int argc, char **argv)
{
    AccelCPUState vcpus[4] = { 0 };
    unsigned int pieces = 0;
    uint64_t base = 1ULL << 40;
    Slot slot = { .at = base + 4096, .size = 4096, .host = low, .readonly = true };
    CHECK(argc == 3);
    whp.WHvMapGpaRange = map;
    whp.WHvUnmapGpaRange = unmap;
    whp.WHvGetVirtualProcessorRegisters = get_regs;
    whp.WHvSetVirtualProcessorRegisters = set_regs;
    whp.WHvCreateVirtualProcessor = create;
    whp.WHvDeleteVirtualProcessor = destroy;
    whp.WHvCancelRunVirtualProcessor = kick;
    whp.WHvTranslateGva = translate;
    whp.WHvSuspendPartitionTime = pause_clock;
    whp.WHvResumePartitionTime = resume_clock;
    rs->low_bit = 40;
    rs->low = low;
    rs->low_used = sizeof(low);
    rs->low_made[0] = true;
    qemu_mutex_init(&rs->slots_lock);
    rs->slots = g_array_new(false, true, sizeof(Slot));
    check_monitor(argv[1], true);
    check_monitor(argv[2], false);
    check_monitor("absent.bin", false);
    PASS(pinned_monitor);
    CHECK(sizeof(MonitorBoot) == 408 && offsetof(MonitorBoot, apic_hz) == 400);
    CHECK(offsetof(MonitorBoot, midr) == 396);
    PASS(boot_layout);
    memset(low, 0xff, sizeof(low));
    write_tables();
    CHECK(ldq_le_p(low + AT_TABLES) == 0x2003 && !ldq_le_p(low + AT_TABLES + 8));
    PASS(reset_tables);
    for (unsigned int i = 0; i < 4; i++) {
        CPUState cpu = { .cpu_index = i };
        start_vcpu(&vcpus[i], i);
        gate_kick(&cpu);
        start_vcpu(&vcpus[i], i);
    }
    CHECK(creates == 8 && deletes == 4);
    PASS(four_vcpu_reset);
    CHECK(kicked == 15);
    PASS(four_vcpu_cancel);
    CHECK(clock_stop());
    clock_go_on(100);
    CHECK(pauses == 1 && resumes == 1);
    PASS(clock_pair);
    each_piece(4 * GiB - 8, 16, piece, &pieces);
    CHECK(pieces == 2);
    PASS(split_low_memory);
    bad_map = true;
    CHECK(FAILED(make_slot(slot)) && !find_slot(slot.at, slot.size));
    bad_map = false;
    PASS(mapping_failure);
    slot.ahead = true;
    CHECK(SUCCEEDED(make_slot(slot)) && !drop_slot(slot.at, slot.size, false));
    CHECK(drop_slot(slot.at, slot.size, true) && !find_slot(slot.at, slot.size));
    PASS(ahead_unmap);
    slot.ahead = false;
    CHECK(SUCCEEDED(make_slot(slot)) && rs->slots->len == 1);
    test_io(vcpus, base);
    CHECK(drop_slot(slot.at, slot.size, false) && maps == 3 && unmaps == 2);
    CHECK(!find_slot(slot.at, slot.size) && errors == 6);
    PASS(slot_reuse_and_reentry);
    g_array_free(rs->slots, true);
    qemu_mutex_destroy(&rs->slots_lock);
    return 0;
}
