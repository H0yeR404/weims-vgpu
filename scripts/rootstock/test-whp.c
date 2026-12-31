/* SPDX-License-Identifier: GPL-2.0-or-later */
/* Links QEMU's Windows backend object. The table below contains no WHP code. */
#include "qemu/osdep.h"
#include <glib/gstdio.h>
#include "windows-whp.h"
#include "lines.h"

#define CHECK(c) do {                                                        \
    if (!(c)) {                                                              \
        fprintf(stderr, "check failed at %d: %s\n", __LINE__, #c);           \
        exit(1);                                                             \
    }                                                                        \
} while (0)
#define OK(c) CHECK((c) == S_OK)
#define REJECT(c) CHECK(FAILED(c))
#define TEST(name) do { name(); printf("PASS " #name "\n"); } while (0)

typedef struct Change {
    uint64_t at, size;
    void *host;
    unsigned flags;
} Change;

typedef struct Fake {
    bool hypervisor, short_read, bad_set, no_clock, no_apic, no_deadline;
    unsigned width_bits;
    int fail_step, next_step, failed_cpu;
    unsigned creates, deletes, cpus, settings, runs, interrupts, target;
    uint64_t live, regs[MONITOR_MAX_CPUS][18];
    unsigned changes, fail_change;
    Change change[24];
    HANDLE entered[MONITOR_MAX_CPUS], leave[MONITOR_MAX_CPUS];
    LONG cancels[MONITOR_MAX_CPUS];
    unsigned bus_count, width;
    uint64_t bus_at, value;
    unsigned translations;
    bool remove_during_translation;
    uint64_t code_page[2];
    HRESULT translate_hr;
    WHV_TRANSLATE_GVA_RESULT_CODE translate_result;
    bool write, recurse, block_cancel;
    const RSExit *racing_mov;
    RSExit *exit;
} Fake;

static Fake fake;
static RSPartition vm;
static WHV_X64_CPUID_RESULT power = { .Function = 0x80000007, .Edx = 256 };
static uint8_t memory[0x10000] __attribute__((aligned(4096)));

static HRESULT WINAPI capability(WHV_CAPABILITY_CODE key, void *to,
                                  UINT32 size, UINT32 *written)
{
    *written = fake.short_read ? 1 : size;
    if (key == WHvCapabilityCodeHypervisorPresent) {
        CHECK(size == sizeof(BOOL));
        *(BOOL *)to = fake.hypervisor;
    } else if (key == WHvCapabilityCodeFeatures) {
        WHV_CAPABILITY_FEATURES *features = to;
        CHECK(size == sizeof(*features));
        features->LocalApicEmulation = !fake.no_apic;
        features->Xsave = true;
    } else if (key == WHvCapabilityCodeProcessorFeaturesBanks) {
        WHV_PROCESSOR_FEATURES_BANKS *banks = to;
        CHECK(size == sizeof(*banks));
        banks->BanksCount = 2;
        banks->Bank1.TscDeadlineTmrSupport = !fake.no_deadline;
    } else if (key == WHvCapabilityCodePhysicalAddressWidth) {
        CHECK(size == sizeof(UINT32));
        *(UINT32 *)to = fake.width_bits;
    } else {
        CHECK(key == WHvCapabilityCodeProcessorClockFrequency && size == 8);
        *(uint64_t *)to = fake.no_clock ? 0 : UINT64_C(3200000000);
    }
    return S_OK;
}

static HRESULT step(void)
{
    return ++fake.next_step == fake.fail_step ? E_FAIL : S_OK;
}

static HRESULT WINAPI create(WHV_PARTITION_HANDLE *out)
{
    if (FAILED(step())) {
        return E_FAIL;
    }
    fake.creates++;
    *out = (WHV_PARTITION_HANDLE)&fake;
    return S_OK;
}

static HRESULT WINAPI set(WHV_PARTITION_HANDLE h, WHV_PARTITION_PROPERTY_CODE key,
                           const void *p, UINT32 n)
{
    CHECK(h == (WHV_PARTITION_HANDLE)&fake);
    switch (key) {
    case WHvPartitionPropertyCodeProcessorCount:
        CHECK(n == 4 && !fake.settings);
        fake.cpus = *(const unsigned *)p;
        break;
    case WHvPartitionPropertyCodeLocalApicEmulationMode:
        CHECK(n == 4 && *(const unsigned *)p == 2);
        break;
    case WHvPartitionPropertyCodeCpuidResultList:
        CHECK(n == sizeof(power) && !memcmp(p, &power, n));
        break;
    default:
        return E_FAIL;
    }
    fake.settings++;
    return step();
}

static HRESULT WINAPI setup(WHV_PARTITION_HANDLE h)
{
    CHECK(fake.settings == 3);
    return step();
}

static HRESULT WINAPI destroy(WHV_PARTITION_HANDLE h)
{
    CHECK(h == (WHV_PARTITION_HANDLE)&fake && !fake.live && !vm.running);
    fake.deletes++;
    return S_OK;
}

static HRESULT WINAPI add_cpu(WHV_PARTITION_HANDLE h, UINT32 id, UINT32 flags)
{
    CHECK(id < fake.cpus && flags == 0);
    if ((int)id == fake.failed_cpu) {
        return E_FAIL;
    }
    CHECK(!(fake.live & (UINT64_C(1) << id)));
    fake.live |= UINT64_C(1) << id;
    return S_OK;
}

static HRESULT WINAPI del_cpu(WHV_PARTITION_HANDLE h, UINT32 id)
{
    CHECK(!vm.running && (fake.live & (UINT64_C(1) << id)));
    fake.live &= ~(UINT64_C(1) << id);
    return S_OK;
}

static HRESULT WINAPI get_regs(WHV_PARTITION_HANDLE h, UINT32 id,
                                const WHV_REGISTER_NAME *names, UINT32 count,
                                WHV_REGISTER_VALUE *vals)
{
    for (unsigned i = 0; i < count; i++) {
        CHECK(names[i] < 18);
        vals[i].Reg64 = fake.regs[id][names[i]];
    }
    return S_OK;
}

static HRESULT WINAPI set_regs(WHV_PARTITION_HANDLE h, UINT32 id,
                                const WHV_REGISTER_NAME *names, UINT32 count,
                                const WHV_REGISTER_VALUE *v)
{
    CHECK(id < fake.cpus);
    if (fake.bad_set) {
        return E_FAIL;
    }
    if (count > 2) {
        CHECK(count == 17 && names[0] == WHvX64RegisterCs);
        CHECK(v[0].Segment.Attributes == 0xa09b && v[0].Segment.Selector == 8);
        CHECK(v[3].Reg64 == 0x80000031 && v[4].Reg64 == RS_TABLES);
        CHECK(v[5].Reg64 == 0x620 && v[6].Reg64 == 0xd00);
        CHECK(v[7].Reg64 == RS_IMAGE && v[8].Reg64 == RS_BOOT);
        CHECK(v[9].Reg64 == id && v[10].Reg64 == 2);
        CHECK(names[11] == WHvRegisterInternalActivityState && !v[11].Reg64);
        CHECK(v[16].Segment.Attributes == 0xc093);
    }
    for (unsigned i = 0; i < count; i++) {
        if (names[i] < 18) {
            fake.regs[id][names[i]] = v[i].Reg64;
        }
    }
    return S_OK;
}

static HRESULT WINAPI map_pages(WHV_PARTITION_HANDLE h, void *host,
                                WHV_GUEST_PHYSICAL_ADDRESS at, UINT64 len,
                                WHV_MAP_GPA_RANGE_FLAGS flags)
{
    CHECK(vm.held && !vm.running && fake.changes < G_N_ELEMENTS(fake.change));
    fake.change[fake.changes++] = (Change) { at, len, host, flags };
    return fake.fail_change == fake.changes ? E_FAIL : S_OK;
}

static HRESULT WINAPI unmap_pages(WHV_PARTITION_HANDLE h,
                                  WHV_GUEST_PHYSICAL_ADDRESS at, UINT64 len)
{
    return map_pages(h, NULL, at, len, 0);
}

static HRESULT WINAPI run(WHV_PARTITION_HANDLE h, UINT32 id, void *buf, UINT32 n)
{
    WHV_RUN_VP_EXIT_CONTEXT *ctx = buf;
    DWORD timeout = fake.block_cancel ? 12000 : 3500;

    CHECK(n == sizeof(*ctx));
    InterlockedIncrement((LONG *)&fake.runs);
    CHECK(SetEvent(fake.entered[id]));
    CHECK(WaitForSingleObject(fake.leave[id], timeout) == WAIT_OBJECT_0);
    if (fake.racing_mov) {
        *ctx = fake.racing_mov->ctx;
    } else {
        ctx->ExitReason = WHvRunVpExitReasonCanceled;
    }
    return S_OK;
}

static HRESULT WINAPI cancel(WHV_PARTITION_HANDLE h, UINT32 id, UINT32 flags)
{
    CHECK(!flags);
    if (fake.block_cancel) {
        return S_OK; /* A successful request without an exit is not an ack. */
    }
    /* Model a cancel lost between the entry decision and the actual run. */
    if (InterlockedIncrement(&fake.cancels[id]) > 1) {
        CHECK(SetEvent(fake.leave[id]));
    } else if (id & 1) {
        return E_FAIL;
    }
    return S_OK;
}

static HRESULT WINAPI interrupt(WHV_PARTITION_HANDLE h,
                                 const WHV_INTERRUPT_CONTROL *irq, UINT32 n)
{
    CHECK(n == 16 && irq->Vector == MONITOR_VECTOR && irq->Type == 0);
    fake.interrupts++;
    fake.target = irq->Destination;
    return S_OK;
}

static HRESULT WINAPI translate(WHV_PARTITION_HANDLE h, UINT32 id,
                                WHV_GUEST_VIRTUAL_ADDRESS pc,
                                WHV_TRANSLATE_GVA_FLAGS flags,
                                WHV_TRANSLATE_GVA_RESULT *result,
                                WHV_GUEST_PHYSICAL_ADDRESS *gpa)
{
    CHECK(h == vm.handle && id == 0 && pc >= 0x3000 && pc < 0x5000);
    CHECK(flags == WHvTranslateGvaFlagValidateExecute);
    fake.translations++;
    if (fake.remove_during_translation) {
        OK(rs_freeze(&vm));
        OK(rs_unmap(&vm, RS_4G, 4096, RS_BEFORE_DELETE));
        rs_thaw(&vm);
    }
    result->ResultCode = fake.translate_result;
    *gpa = fake.code_page[(pc >> 12) - 3] + (pc & 4095);
    return fake.translate_hr;
}

static void prepare(void)
{
    memset(&fake, 0, sizeof(fake));
    memset(&vm, 0, sizeof(vm));
    fake.hypervisor = true;
    fake.failed_cpu = -1;
    fake.width_bits = 39;
    vm.api = (RSApi) {
        .WHvGetCapability = capability,
        .WHvCreatePartition = create,
        .WHvSetPartitionProperty = set,
        .WHvSetupPartition = setup,
        .WHvDeletePartition = destroy,
        .WHvCreateVirtualProcessor = add_cpu,
        .WHvDeleteVirtualProcessor = del_cpu,
        .WHvSetVirtualProcessorRegisters = set_regs,
        .WHvGetVirtualProcessorRegisters = get_regs,
        .WHvMapGpaRange = map_pages,
        .WHvUnmapGpaRange = unmap_pages,
        .WHvTranslateGva = translate,
        .WHvRunVirtualProcessor = run,
        .WHvCancelRunVirtualProcessor = cancel,
        .WHvRequestInterrupt = interrupt,
    };
}

static void boot(unsigned n)
{
    prepare();
    OK(rs_capabilities(&vm));
    OK(rs_create(&vm, n, 38, &power));
    OK(rs_freeze(&vm));
    OK(rs_reset(&vm));
    rs_thaw(&vm);
}

/* Compile the actual three preflight functions, replacing the library
 * boundary, CPUID, file search and error sink. The image bytes are real. */
typedef struct RootstockState {
    const char *monitor, *check;
    uint8_t *image;
    size_t image_size;
    unsigned pa_bits;
    RSPartition vm;
    HMODULE module;
} RootstockState;

static bool missing_dll, missing_cancel, no_cpuid;

static HMODULE test_load(const WCHAR *name, HANDLE file, DWORD flags)
{
    CHECK(!wcscmp(name, L"WinHvPlatform.dll") && !file);
    CHECK(flags == LOAD_LIBRARY_SEARCH_SYSTEM32);
    return missing_dll ? NULL : (HMODULE)&fake;
}

static FARPROC test_proc(HMODULE module, const char *symbol)
{
    CHECK(module == (HMODULE)&fake);
    if (missing_cancel && !strcmp(symbol, "WHvCancelRunVirtualProcessor")) {
        return NULL;
    }
#define RESOLVE(name) if (!strcmp(symbol, #name)) { return (FARPROC)vm.api.name; }
    RS_API(RESOLVE)
#undef RESOLVE
    return NULL;
}

static bool test_cpuid(unsigned leaf, unsigned sub, unsigned *a, unsigned *b,
                       unsigned *c, unsigned *d)
{
    *a = leaf == 0x80000008 ? 39 : UINT32_MAX;
    *b = *c = *d = UINT32_MAX;
    return !no_cpuid;
}

#define Error GError
#define error_setg(to, ...) \
    g_set_error(to, g_quark_from_static_string("preflight"), 1, __VA_ARGS__)
#define qemu_find_file(type, name) g_strdup(name)
#define LoadLibraryExW test_load
#define GetProcAddress test_proc
#define __get_cpuid_count test_cpuid
#include "probe.inc"
#undef __get_cpuid_count
#undef GetProcAddress
#undef LoadLibraryExW
#undef qemu_find_file
#undef error_setg
#undef Error

static void expect_probe(const char *image, const char *version, const char *why)
{
    RootstockState s = { .monitor = image, .check = version };
    WHV_X64_CPUID_RESULT flags = { 0 };
    g_autoptr(GError) err = NULL;
    bool ok = probe(&s, &flags, &err);

    CHECK(!fake.creates && !s.vm.handle);
    CHECK(ok == !why);
    if (why) {
        CHECK(err && strstr(err->message, why));
    } else if (strcmp(version, "abi")) {
        CHECK(!err && s.pa_bits == 38 && flags.Function == 0x80000007);
    }
    g_free(s.image);
}

static void test_preflight(const char *pinned, const char *looks)
{
    prepare();
    missing_dll = true;
    expect_probe(NULL, "on", "not found");
    expect_probe(looks, "abi", "beta.2");
    expect_probe(pinned, "abi", NULL);
    expect_probe(pinned, "on", "Platform is unavailable");
    missing_dll = false;
    missing_cancel = true;
    expect_probe(pinned, "on", "WHvCancelRunVirtualProcessor");
    missing_cancel = false;
    fake.hypervisor = false;
    expect_probe(pinned, "on", "unavailable");
    fake.hypervisor = true;
    no_cpuid = true;
    expect_probe(pinned, "on", "CPU feature");
    no_cpuid = false;
    expect_probe("rootstock.bin", "on", "not found");
    expect_probe(pinned, "on", NULL);
    expect_probe(pinned, "27.2.1", NULL);
    expect_probe(pinned, "26.7.2", "unsupported");
    expect_probe(pinned, "27.", "unsupported");
    expect_probe(pinned, "27.1b", "unsupported");
    expect_probe(pinned, "27.1.2.3", "unsupported");
}

static void test_capability(void)
{
    prepare();
    fake.hypervisor = false;
    REJECT(rs_capabilities(&vm));
    fake.hypervisor = true;
    fake.short_read = true;
    REJECT(rs_capabilities(&vm));
    fake.short_read = false;
    fake.no_apic = true;
    REJECT(rs_capabilities(&vm));
    fake.no_apic = false;
    fake.no_deadline = true;
    REJECT(rs_capabilities(&vm));
    fake.no_deadline = false;
    fake.width_bits = 36;
    REJECT(rs_capabilities(&vm));
    fake.width_bits = 39;
    fake.no_clock = true;
    REJECT(rs_capabilities(&vm));
    fake.no_clock = false;
    OK(rs_capabilities(&vm));
    CHECK(vm.tsc_hz == UINT64_C(3200000000) && fake.creates == 0);
    REJECT(rs_create(&vm, 1, 39, &power));
    CHECK(fake.creates == 0);
}

static void test_setup_failure_cleanup(void)
{
    prepare();
    REJECT(rs_create(&vm, 0, 38, &power));
    REJECT(rs_create(&vm, 65, 38, &power));
    REJECT(rs_create(&vm, 1, 35, &power));
    CHECK(!fake.creates);
    for (int i = 1; i <= 5; i++) {
        prepare();
        fake.fail_step = i;
        OK(rs_capabilities(&vm));
        REJECT(rs_create(&vm, 4, 38, &power));
        CHECK(!vm.handle && fake.creates == fake.deletes);
    }
    for (int fail = 0; fail < 5; fail++) {
        prepare();
        fake.failed_cpu = fail;
        fake.bad_set = fail == 4;
        OK(rs_capabilities(&vm));
        OK(rs_create(&vm, 4, 38, &power));
        OK(rs_freeze(&vm));
        REJECT(rs_reset(&vm));
        rs_thaw(&vm);
        OK(rs_destroy(&vm));
        CHECK(!fake.live && fake.deletes == 1);
    }
}

static void test_registers_and_tables(void)
{
    uint64_t *table = (uint64_t *)(memory + RS_TABLES);

    boot(64);
    CHECK(fake.live == UINT64_MAX);
    for (unsigned i = 0; i < 64; i++) {
        CHECK(fake.regs[i][WHvX64RegisterRip] == RS_IMAGE);
        CHECK(fake.regs[i][WHvX64RegisterRsi] == i);
    }
    memset(memory, 0xff, sizeof(memory));
    rs_tables(memory);
    CHECK(table[0] == 0x2003 && !table[1] && table[515] == 0x6003);
    CHECK(table[1024] == 0x83 && table[3071] == 0xffe00083);
    CHECK(memory[0xfff] == 255 && memory[0x7000] == 255);
    OK(rs_destroy(&vm));
    OK(rs_destroy(&vm));
}

static void test_boot_abi(void)
{
    MonitorBoot info = {
        .arm_entry = 0x1f000, .arm_x0 = 0xfeedface11223344ULL,
        .gicd = 0x10000000, .gicr = 0x10010000, .spis = 256,
        .ram = { RS_4G, 2 * RS_4G },
    };
    boot(4);
    for (uint64_t size = 1 << 30; size <= 0xfe000000; size += 2 << 20) {
        rs_boot_info(&vm, &info, size, 5791744);
        CHECK(info.magic == MONITOR_MAGIC && info.version == 8 && info.cpus == 4);
        CHECK(info.counter_hz == 24000000 && info.tsc_hz == UINT64_C(3200000000));
        CHECK(info.pa_bits == 38 && info.low_base == (UINT64_C(1) << 38));
        CHECK(info.arm_entry == 0x1f000 && info.arm_x0 == 0xfeedface11223344ULL);
        CHECK(info.gicd == 0x10000000 && info.gicr == 0x10010000 && info.spis == 256);
        CHECK(info.image.at + info.image.len < info.heap.at);
        CHECK(info.heap.at + info.heap.len == info.cache.at);
        CHECK(info.cache.at + info.cache.len == size && !(info.cache.at & 0x1fffff));
        CHECK(!info.reserved && !info.store_len && !info.own_cpus && info.mwait_leaves);
    }
    OK(rs_destroy(&vm));
}

typedef struct Work {
    unsigned id;
    RSExit out;
} Work;

static DWORD WINAPI worker(void *opaque)
{
    Work *w = opaque;
    OK(rs_run(&vm, w->id, &w->out));
    CHECK(w->out.ctx.ExitReason == (fake.racing_mov ?
          WHvRunVpExitReasonMemoryAccess : WHvRunVpExitReasonCanceled));
    return 0;
}

static void parallel_round(unsigned round)
{
    enum { N = 4 };
    Work jobs[N] = { 0 };
    HANDLE threads[N];
    RSExit out = { 0 };

    boot(N);
    OK(rs_kick(&vm, 0));
    CHECK(rs_run(&vm, 0, &out) == S_FALSE && !fake.runs);
    for (unsigned i = 0; i < N; i++) {
        fake.entered[i] = CreateEvent(NULL, true, false, NULL);
        fake.leave[i] = CreateEvent(NULL, true, false, NULL);
        jobs[i].id = i;
        threads[i] = CreateThread(NULL, 0, worker, &jobs[i], 0, NULL);
        CHECK(threads[i]);
    }
    CHECK(WaitForMultipleObjects(N, fake.entered, true, 3000) == WAIT_OBJECT_0);
    REJECT(rs_run(&vm, 2, &out));
    if (round % 2) {
        OK(rs_kick(&vm, 1));
        OK(rs_stop(&vm));
    } else {
        OK(rs_freeze(&vm));
        CHECK(!vm.running && rs_run(&vm, 1, &out) == S_FALSE);
        OK(rs_map(&vm, (RSSlot) { RS_4G, 4096, memory }));
        OK(rs_unmap(&vm, RS_4G, 4096, RS_DELETE));
        rs_thaw(&vm);
    }
    CHECK(WaitForMultipleObjects(N, threads, true, 3000) == WAIT_OBJECT_0);
    for (unsigned i = 0; i < N; i++) {
        CHECK(fake.cancels[i] >= 2);
        CloseHandle(threads[i]);
        CloseHandle(fake.entered[i]);
        CloseHandle(fake.leave[i]);
    }
    CHECK(fake.runs == N && !vm.running);
    OK(rs_freeze(&vm));
    OK(rs_reset(&vm));
    CHECK(!vm.stopped && !vm.kicked && fake.live == 15);
    rs_thaw(&vm);
    OK(rs_destroy(&vm));
    CHECK(!fake.live && fake.deletes == 1);
}

static void test_racing_cancel_reset_and_stop(void)
{
    for (unsigned i = 0; i < 100; i++) {
        parallel_round(i);
    }
}

/* A stuck worker must prevent the unmap. No unmap may occur merely because
 * the platform accepted the cancellation request. */
static void test_unacknowledged_cancel(void)
{
    RSSlot s = { RS_4G, 4096, memory };
    Work job = { 0 };
    HANDLE thread;

    boot(1);
    OK(rs_freeze(&vm));
    OK(rs_map(&vm, s));
    rs_thaw(&vm);
    fake.block_cancel = true;
    fake.entered[0] = CreateEvent(NULL, true, false, NULL);
    fake.leave[0] = CreateEvent(NULL, true, false, NULL);
    thread = CreateThread(NULL, 0, worker, &job, 0, NULL);
    CHECK(thread && WaitForSingleObject(fake.entered[0], 3000) == WAIT_OBJECT_0);
    CHECK(rs_freeze(&vm) == HRESULT_FROM_WIN32(ERROR_TIMEOUT));
    CHECK(!vm.held && vm.running == 1 && vm.slots->len == 1 && fake.changes == 1);
    CHECK(SetEvent(fake.leave[0]));
    CHECK(WaitForSingleObject(thread, 3000) == WAIT_OBJECT_0);
    CloseHandle(thread);
    CloseHandle(fake.entered[0]);
    CloseHandle(fake.leave[0]);
    OK(rs_freeze(&vm));
    OK(rs_unmap(&vm, s.at, s.length, RS_DELETE));
    CHECK(!vm.slots->len && fake.changes == 2);
    rs_thaw(&vm);
    OK(rs_destroy(&vm));
}

static void test_split_map_and_rollback(void)
{
    RSSlot s = { .at = RS_4G - 4096, .length = 12288, .host = memory };

    boot(2);
    OK(rs_freeze(&vm));
    fake.fail_change = 2;
    REJECT(rs_map(&vm, s));
    CHECK(!vm.slots->len && fake.changes == 3);
    CHECK(fake.change[0].at == vm.low_base + RS_4G - 4096);
    CHECK(fake.change[0].size == 4096 && fake.change[0].flags == 3);
    CHECK(fake.change[1].at == RS_4G && fake.change[1].size == 8192);
    CHECK(fake.change[1].host == memory + 4096);
    CHECK(fake.change[2].at == fake.change[0].at && !fake.change[2].host);
    OK(rs_map(&vm, s));
    REJECT(rs_map(&vm, s));
    REJECT(rs_map(&vm, (RSSlot) { RS_4G, 4096, memory }));
    REJECT(rs_map(&vm, (RSSlot) { vm.low_base - 4096, 8192, memory }));
    REJECT(rs_map(&vm, (RSSlot) { 1, 4096, memory }));
    REJECT(rs_map(&vm, (RSSlot) { 0, 4096, memory + 1 }));
    REJECT(rs_map(&vm, (RSSlot) { 0, 0, memory }));
    fake.fail_change = 7;
    REJECT(rs_unmap(&vm, s.at, s.length, RS_DELETE));
    CHECK(fake.changes == 8 && fake.change[7].host == memory);
    CHECK(vm.slots->len == 1);
    OK(rs_unmap(&vm, s.at, s.length, RS_DELETE));
    CHECK(!vm.slots->len);
    rs_thaw(&vm);
    OK(rs_destroy(&vm));
}

static void test_ahead_and_reuse(void)
{
    RSSlot s = { .at = RS_4G, .length = 4096, .host = memory, .ahead = true };
    boot(2);
    OK(rs_freeze(&vm));
    OK(rs_map(&vm, s));
    OK(rs_unmap(&vm, s.at, s.length, RS_UNDO_AHEAD));
    CHECK(vm.slots->len == 0);
    OK(rs_map(&vm, s));
    s.ahead = false;
    s.host += 4096;
    REJECT(rs_map(&vm, s));
    s.host -= 4096;
    OK(rs_map(&vm, s));
    CHECK(fake.changes == 3 && vm.slots->len == 1);
    CHECK(rs_unmap(&vm, s.at, s.length, RS_UNDO_AHEAD) == S_FALSE);
    OK(rs_unmap(&vm, s.at, s.length, RS_BEFORE_DELETE));
    CHECK(!g_array_index(vm.slots, RSSlot, 0).host);
    CHECK(rs_unmap(&vm, s.at, s.length, RS_BEFORE_DELETE) == S_FALSE);
    REJECT(rs_map(&vm, s));
    OK(rs_unmap(&vm, s.at, s.length, RS_DELETE));
    CHECK(fake.changes == 4 && vm.slots->len == 0);
    s.host += 4096;
    s.readonly = true;
    OK(rs_map(&vm, s));
    CHECK(fake.change[4].host == memory + 4096 && fake.change[4].flags == 1);
    OK(rs_unmap(&vm, s.at, s.length, RS_DELETE));
    rs_thaw(&vm);
    OK(rs_destroy(&vm));
}

static void test_plain_memory(void)
{
    RSSlot s = { .at = 0x101000, .length = 0x20000, .host = memory, .plain = true };
    MonitorShared shared = { 0 };

    boot(2);
    OK(rs_freeze(&vm));
    OK(rs_map(&vm, s));
    rs_plain(&vm, &shared, (MonitorSpan) { 0x110000, 4096 });
    CHECK(!shared.plain_changes);
    rs_plain(&vm, &shared, (MonitorSpan) { 0 });
    CHECK(shared.plain_changes == 1 && shared.plain[0][0] == 0x110000);
    CHECK(shared.plain[0][1] == 65536 && !shared.plain[1][1]);
    rs_plain(&vm, &shared, (MonitorSpan) { 0 });
    CHECK(shared.plain_changes == 1);
    OK(rs_unmap(&vm, s.at, s.length, RS_DELETE));
    rs_plain(&vm, &shared, (MonitorSpan) { 0 });
    CHECK(shared.plain_changes == 2 && !shared.plain[0][1]);
    rs_thaw(&vm);
    OK(rs_destroy(&vm));
}

static void bus(void *opaque, uint64_t at, uint8_t *data,
                unsigned size, bool write)
{
    fake.bus_count++;
    fake.width = size;
    fake.bus_at = at;
    fake.write = write;
    if (write) {
        fake.value = 0;
        memcpy(&fake.value, data, size);
    } else {
        memcpy(data, &fake.value, size);
    }
    if (fake.recurse) {
        uint32_t call;
        RSExit nested;
        /* Self-remapping a BAR must not deadlock or reissue the MOV. */
        REJECT(rs_handle(&vm, 0, fake.exit, bus, NULL, &call));
        REJECT(rs_run(&vm, 0, &nested));
        OK(rs_freeze(&vm));
        OK(rs_map(&vm, (RSSlot) { RS_4G * 2, 4096, memory }));
        OK(rs_unmap(&vm, RS_4G * 2, 4096, RS_DELETE));
        rs_thaw(&vm);
        OK(rs_kick(&vm, 0));
    }
}

static RSExit mov_exit(uint64_t at, unsigned size, bool write, unsigned reg)
{
    RSExit out = { .epoch = vm.epoch };
    WHV_MEMORY_ACCESS_CONTEXT *m = &out.ctx.MemoryAccess;
    unsigned n = 0;
    out.ctx.ExitReason = WHvRunVpExitReasonMemoryAccess;
    out.ctx.VpContext.Rip = fake.regs[0][WHvX64RegisterRip] = 0x2000;
    m->AccessInfo.AccessType = write ? WHvMemoryAccessWrite : WHvMemoryAccessRead;
    m->Gpa = at < RS_4G ? vm.low_base + at : at;
    if (size == 2) {
        m->InstructionBytes[n++] = 0x66;
    }
    m->InstructionBytes[n++] = 0x40 | (size == 8 ? 8 : 0) | (reg & 8 ? 4 : 0);
    m->InstructionBytes[n++] = 0x88 | (size == 1 ? 0 : 1) | (write ? 0 : 2);
    m->InstructionBytes[n++] = ((reg & 7) << 3) | 4;
    m->InstructionBytes[n++] = 0x25;
    m->InstructionByteCount = n + 4;
    return out;
}

static HRESULT dispatch(RSExit *out)
{
    uint32_t call = UINT32_MAX;
    HRESULT hr;
    fake.exit = out;
    hr = rs_handle(&vm, 0, out, bus, NULL, &call);
    CHECK(!call);
    return hr;
}

/* Reproduce a WHP write-protection exit. This exit carries a GPA, but
 * neither a linear data address nor any instruction bytes. */
static RSExit rom_fault(uint64_t at, uint64_t pc)
{
    RSExit x = { .epoch = vm.epoch };
    WHV_MEMORY_ACCESS_CONTEXT *m = &x.ctx.MemoryAccess;

    x.ctx.ExitReason = WHvRunVpExitReasonMemoryAccess;
    x.ctx.VpContext.Cs.Long = true;
    x.ctx.VpContext.ExecutionState.EferLma = true;
    x.ctx.VpContext.Rip = fake.regs[0][WHvX64RegisterRip] = pc;
    m->Gpa = at < RS_4G ? vm.low_base + at : at;
    m->AccessInfo.AccessType = WHvMemoryAccessWrite;
    return x;
}

static void map_rom(uint64_t at)
{
    RSSlot s = { .at = at, .length = 4096, .host = memory + 0x8000,
                 .readonly = true };

    vm.low = memory;
    vm.low_size = 0x8000;
    fake.code_page[0] = 0x4000;
    fake.code_page[1] = 0x1000;
    OK(rs_freeze(&vm));
    OK(rs_map(&vm, s));
    rs_thaw(&vm);
}

static void test_rom_write(void)
{
    static const uint64_t pages[] = { RS_4G + 0x40000, RS_4G - 4096, RS_4G };
    static const struct {
        unsigned size, len;
        uint8_t code[3];
    } cases[] = {
        { 8, 3, { 0x48, 0x89, 0x06 } },
        { 4, 2, { 0x89, 0x06 } },
        { 2, 3, { 0x66, 0x89, 0x06 } },
        { 1, 2, { 0x88, 0x06 } },
    };
    uint64_t ax = UINT64_C(0x3210ffeeddccbb55);

    boot(1);
    for (unsigned p = 0; p < G_N_ELEMENTS(pages); p++) {
        map_rom(pages[p]);
        memset(memory + 0x8000, 0xa7, 4096);
        for (unsigned i = 0; i < G_N_ELEMENTS(cases); i++) {
            uint64_t at = pages[p] + (i ? 5 : 0);
            RSExit x = rom_fault(at, 0x3210);
            unsigned before = fake.bus_count;
            uint64_t mask = UINT64_MAX >> (64 - 8 * cases[i].size);

            memcpy(memory + 0x4210, cases[i].code, cases[i].len);
            fake.regs[0][WHvX64RegisterRax] = ax;
            fake.regs[0][WHvX64RegisterRsi] = at;
            OK(dispatch(&x));
            CHECK(fake.width == cases[i].size && fake.write);
            CHECK(fake.bus_at == at && fake.value == (ax & mask));
            CHECK(fake.regs[0][WHvX64RegisterRip] == 0x3210 + cases[i].len);
            CHECK(!x.ctx.MemoryAccess.InstructionByteCount);
            CHECK(dispatch(&x) == S_FALSE && fake.bus_count == before + 1);
            ax++;
        }
        for (unsigned k = 0; k < 4096; k++) {
            CHECK(memory[0x8000 + k] == 0xa7);
        }
        OK(rs_freeze(&vm));
        OK(rs_unmap(&vm, pages[p], 4096, RS_DELETE));
        rs_thaw(&vm);
    }
    CHECK(fake.bus_count == 12 && fake.translations == 12);
    OK(rs_destroy(&vm));
}

static void test_rom_instruction_boundary(void)
{
    RSExit x;

    boot(1);
    map_rom(RS_4G);
    fake.regs[0][WHvX64RegisterRsi] = RS_4G;
    /* Adjacent linear pages are deliberately not adjacent in the GPA map. */
    x = rom_fault(RS_4G, 0x3ffe);
    memcpy(memory + 0x4ffe, "\x48\x89", 2);
    memory[0x5000] = 0xcc;
    memory[0x1000] = 0x06;
    fake.code_page[1] = vm.low_size;
    REJECT(dispatch(&x));
    CHECK(!fake.bus_count && fake.translations == 2);
    fake.code_page[1] = 0x1000;
    OK(dispatch(&x));
    CHECK(fake.bus_count == 1 && fake.translations == 4 && fake.width == 8);
    CHECK(fake.regs[0][WHvX64RegisterRip] == 0x4001);
    /* An instruction ending exactly at the boundary needs only one page. */
    x = rom_fault(RS_4G, 0x3ffe);
    memcpy(memory + 0x4ffe, "\x89\x06", 2);
    fake.code_page[1] = vm.low_size;
    OK(dispatch(&x));
    CHECK(fake.bus_count == 2 && fake.translations == 5 && fake.width == 4);
    OK(rs_destroy(&vm));
}

static void test_rom_bad_fetch(void)
{
    RSExit x;

    boot(1);
    map_rom(RS_4G);
    x = rom_fault(RS_4G, 0x3000);
    fake.regs[0][WHvX64RegisterRsi] = RS_4G;
    memcpy(memory + 0x4000, "\x48\x89\x06", 3);
    x.epoch--;
    CHECK(dispatch(&x) == S_FALSE);
    x.epoch++;
    x.ctx.MemoryAccess.AccessInfo.GpaUnmapped = true;
    CHECK(dispatch(&x) == S_FALSE);
    x.ctx.MemoryAccess.AccessInfo.GpaUnmapped = false;
    x.ctx.MemoryAccess.AccessInfo.AccessType = WHvMemoryAccessRead;
    CHECK(dispatch(&x) == S_FALSE);
    x.ctx.MemoryAccess.AccessInfo.AccessType = WHvMemoryAccessWrite;
    x.ctx.VpContext.Cs.Long = false;
    REJECT(dispatch(&x));
    x.ctx.VpContext.Cs.Long = true;
    CHECK(!fake.translations);
    fake.translate_hr = E_FAIL;
    CHECK(dispatch(&x) == E_FAIL);
    fake.translate_hr = S_OK;
    fake.translate_result = WHvTranslateGvaResultPrivilegeViolation;
    REJECT(dispatch(&x));
    fake.translate_result = WHvTranslateGvaResultSuccess;
    fake.code_page[0] = 0x4001;
    REJECT(dispatch(&x));
    fake.code_page[0] = vm.low_size;
    REJECT(dispatch(&x));
    fake.code_page[0] = 0x4000;
    memory[0x4001] = 0x8b; /* A load cannot service a write fault. */
    REJECT(dispatch(&x));
    memory[0x4001] = 0x89;
    CHECK(!fake.bus_count && fake.regs[0][WHvX64RegisterRip] == 0x3000);
    fake.remove_during_translation = true;
    CHECK(dispatch(&x) == S_FALSE && !fake.bus_count && fake.translations == 6);
    CHECK(fake.regs[0][WHvX64RegisterRip] == 0x3000);
    x.epoch = vm.epoch;
    CHECK(dispatch(&x) == S_FALSE && !fake.bus_count && fake.translations == 6);
    OK(rs_destroy(&vm));
}

static void test_translate_probe(void)
{
    RootstockState s = { 0 };
    WHV_X64_CPUID_RESULT flags = { 0 };
    g_autoptr(GError) err = NULL;

    prepare();
    vm.api.WHvTranslateGva = NULL;
    CHECK(!load_whp(&s, &flags, &err));
    CHECK(err && strstr(err->message, "WHvTranslateGva"));
    CHECK(!fake.creates && !s.vm.handle);
    prepare();
    g_clear_error(&err);
    CHECK(load_whp(&s, &flags, &err) && !err && !fake.creates);
}

static void test_mov_matrix(void)
{
    uint64_t addresses[] = { 0, 0x123456, RS_4G - 8, RS_4G - 1,
                             RS_4G, RS_4G + 1, RS_4G * 2 };
    uint64_t before = UINT64_C(0xfedcba9876543210);
    uint64_t reply = UINT64_C(0x0123456789abcdef);

    boot(1);
    for (unsigned i = 0; i < G_N_ELEMENTS(addresses); i++) {
        for (unsigned size = 1; size <= 8; size *= 2) {
            uint64_t mask = UINT64_MAX >> (64 - size * 8);
            for (unsigned reg = 0; reg < 16; reg++) {
                for (unsigned write = 0; write <= 1; write++) {
                    RSExit out = mov_exit(addresses[i], size, write, reg);
                    uint64_t want = write ? before :
                        (reply & mask) | (size < 4 ? before & ~mask : 0);
                    fake.value = reply;
                    fake.regs[0][reg] = before;
                    OK(dispatch(&out));
                    CHECK(fake.bus_at == addresses[i] && fake.width == size);
                    CHECK(fake.write == write && fake.regs[0][reg] == want);
                    CHECK(!write || fake.value == (before & mask));
                    CHECK(fake.regs[0][WHvX64RegisterRip] ==
                          0x2000 + out.ctx.MemoryAccess.InstructionByteCount);
                }
            }
        }
    }
    CHECK(fake.bus_count == 896);
    OK(rs_destroy(&vm));
}

static void test_mov_length(void)
{
    /* Include bytes from the following instruction and an unreliable
     * WHP length. Only the decoded MOV may advance RIP. */
    static const struct {
        unsigned size, len;
        uint8_t code[10];
    } forms[] = {
        { 1, 2, { 0x8a, 0x06 } },
        { 2, 3, { 0x66, 0x8b, 0x06 } },
        { 4, 3, { 0x8b, 0x45, 0x7f } },
        { 4, 6, { 0x8b, 0x05, 1, 2, 3, 4 } },
        { 8, 4, { 0x48, 0x8b, 0x04, 0x24 } },
        { 8, 8, { 0x4b, 0x8b, 0x84, 0x24, 1, 2, 3, 4 } },
    };

    boot(1);
    for (unsigned i = 0; i < G_N_ELEMENTS(forms); i++) {
        RSExit out = mov_exit(0, forms[i].size, false, 0);
        WHV_MEMORY_ACCESS_CONTEXT *m = &out.ctx.MemoryAccess;
        out.ctx.VpContext.InstructionLength = 1;
        memcpy(m->InstructionBytes, forms[i].code, forms[i].len);
        m->InstructionBytes[forms[i].len] = 0xc3;
        m->InstructionByteCount = forms[i].len + 1;
        OK(dispatch(&out));
        CHECK(fake.width == forms[i].size && fake.bus_count == i + 1);
        CHECK(fake.regs[0][WHvX64RegisterRip] == 0x2000 + forms[i].len);
    }
    OK(rs_destroy(&vm));
}

static void test_bad_mov(void)
{
    RSExit out;
    WHV_MEMORY_ACCESS_CONTEXT *m;

    boot(1);
    out = mov_exit(0, 2, false, 4);
    m = &out.ctx.MemoryAccess;
    for (unsigned n = m->InstructionByteCount; --n; ) {
        m->InstructionByteCount = n;
        REJECT(dispatch(&out));
    }
    out = mov_exit(0, 8, true, 0);
    m->AccessInfo.AccessType = WHvMemoryAccessRead;
    REJECT(dispatch(&out));
    m->AccessInfo.AccessType = WHvMemoryAccessExecute;
    REJECT(dispatch(&out));
    out = mov_exit(0, 8, false, 0);
    m->InstructionBytes[1] = 0xff;
    REJECT(dispatch(&out));
    m->InstructionBytes[0] = 0x8a;
    m->InstructionBytes[1] = 0x20;
    REJECT(dispatch(&out));
    m->InstructionBytes[1] = 0xc0;
    REJECT(dispatch(&out));
    out = mov_exit(0, 1, true, 1);
    m->Gpa = RS_TABLES;
    REJECT(dispatch(&out));
    m->Gpa = vm.low_base + RS_4G;
    REJECT(dispatch(&out));
    m->Gpa = RS_4G;
    m->InstructionByteCount = 17;
    REJECT(dispatch(&out));
    CHECK(!fake.bus_count && fake.regs[0][WHvX64RegisterRip] == 0x2000);
    OK(rs_destroy(&vm));
}

static void test_interrupted_mov(void)
{
    RSExit out, canceled = { 0 };
    RSSlot s = { RS_4G, 4096, memory };

    boot(2);
    out = mov_exit(RS_4G, 4, true, 1);
    canceled.ctx.ExitReason = WHvRunVpExitReasonCanceled;
    CHECK(dispatch(&canceled) == S_FALSE);
    OK(rs_freeze(&vm));
    OK(rs_map(&vm, s));
    rs_thaw(&vm);
    CHECK(dispatch(&out) == S_FALSE);
    out.epoch = vm.epoch;
    CHECK(dispatch(&out) == S_FALSE);
    OK(rs_freeze(&vm));
    OK(rs_unmap(&vm, s.at, s.length, RS_BEFORE_DELETE));
    rs_thaw(&vm);
    out.epoch = vm.epoch;
    CHECK(dispatch(&out) == S_FALSE);
    OK(rs_freeze(&vm));
    OK(rs_unmap(&vm, s.at, s.length, RS_DELETE));
    rs_thaw(&vm);
    out.epoch = vm.epoch;
    fake.regs[0][WHvX64RegisterRip]++;
    CHECK(dispatch(&out) == S_FALSE);
    CHECK(!fake.bus_count);
    fake.regs[0][WHvX64RegisterRip]--;
    fake.recurse = true;
    OK(dispatch(&out));
    CHECK(fake.bus_count == 1 && fake.regs[0][WHvX64RegisterRip] == 0x2008);
    CHECK(rs_run(&vm, 0, &canceled) == S_FALSE);
    CHECK(dispatch(&out) == S_FALSE && fake.bus_count == 1);
    fake.recurse = false;
    out = mov_exit(RS_4G, 4, false, 1);
    fake.bad_set = true;
    REJECT(dispatch(&out));
    CHECK(fake.bus_count == 2);
    OK(rs_destroy(&vm));
}

static void test_mov_wins_cancel(void)
{
    Work job = { 0 };
    RSExit original, next;
    HANDLE thread;

    boot(1);
    original = mov_exit(RS_4G - 1, 8, true, 12);
    fake.regs[0][12] = UINT64_C(0x1122334455667788);
    fake.racing_mov = &original;
    fake.entered[0] = CreateEvent(NULL, true, false, NULL);
    fake.leave[0] = CreateEvent(NULL, true, false, NULL);
    thread = CreateThread(NULL, 0, worker, &job, 0, NULL);
    CHECK(thread && WaitForSingleObject(fake.entered[0], 3000) == WAIT_OBJECT_0);
    OK(rs_kick(&vm, 0));
    CHECK(WaitForSingleObject(thread, 3000) == WAIT_OBJECT_0);
    CloseHandle(thread);
    CloseHandle(fake.entered[0]);
    CloseHandle(fake.leave[0]);
    OK(dispatch(&job.out));
    CHECK(rs_run(&vm, 0, &next) == S_FALSE && fake.runs == 1);
    CHECK(dispatch(&job.out) == S_FALSE);
    CHECK(fake.bus_count == 1 && fake.bus_at == RS_4G - 1 && fake.width == 8);
    CHECK(fake.value == UINT64_C(0x1122334455667788));
    OK(rs_destroy(&vm));
}

static void test_retry_bound(void)
{
    RSExit out;
    boot(1);
    out = mov_exit(0, 4, true, 2);
    out.ctx.MemoryAccess.InstructionByteCount = 0;
    for (unsigned i = 0; i < 64; i++) {
        CHECK(dispatch(&out) == S_FALSE);
    }
    REJECT(dispatch(&out));
    CHECK(!fake.bus_count);
    OK(rs_destroy(&vm));
}

static void test_monitor_port(void)
{
    uint32_t call;
    RSExit out = { 0 };
    WHV_X64_IO_PORT_ACCESS_CONTEXT *io = &out.ctx.IoPortAccess;
    boot(1);
    out.epoch = vm.epoch;
    out.ctx.ExitReason = WHvRunVpExitReasonX64IoPortAccess;
    out.ctx.VpContext.Rip = 0x1000;
    out.ctx.VpContext.InstructionLength = 1;
    io->PortNumber = MONITOR_PORT;
    io->Rax = MONITOR_CALL_RESET;
    io->AccessInfo.AccessSize = 4;
    REJECT(rs_handle(&vm, 0, &out, bus, NULL, &call));
    io->AccessInfo.IsWrite = true;
    io->AccessInfo.RepPrefix = true;
    REJECT(rs_handle(&vm, 0, &out, bus, NULL, &call));
    io->AccessInfo.RepPrefix = false;
    OK(rs_handle(&vm, 0, &out, bus, NULL, &call));
    CHECK(call == MONITOR_CALL_RESET && fake.regs[0][WHvX64RegisterRip] == 0x1001);
    io->PortNumber++;
    REJECT(rs_handle(&vm, 0, &out, bus, NULL, &call));
    CHECK(!call);
    io->PortNumber--;
    OK(rs_freeze(&vm));
    OK(rs_reset(&vm));
    rs_thaw(&vm);
    CHECK(rs_handle(&vm, 0, &out, bus, NULL, &call) == S_FALSE);
    CHECK(!call && fake.regs[0][WHvX64RegisterRip] == RS_IMAGE);
    fake.bad_set = true;
    OK(rs_freeze(&vm));
    REJECT(rs_reset(&vm));
    rs_thaw(&vm);
    CHECK(rs_run(&vm, 0, &out) == S_FALSE && !fake.runs);
    OK(rs_destroy(&vm));
}

static void test_interrupts(void)
{
    MonitorShared s = { 0 };
    boot(4);
    for (unsigned i = 0; i < 256; i++) {
        CHECK(move_line(s.level, s.raised, i, true));
        CHECK(!pulse_line(s.raised, i));
        CHECK(!move_line(s.level, s.raised, i, false));
        CHECK(!s.level[i / 64] && s.raised[i / 64] == (UINT64_C(1) << (i % 64)));
        s.raised[i / 64] = 0;
        CHECK(pulse_line(s.raised, i));
        CHECK(!s.level[i / 64]);
        s.raised[i / 64] = 0;
        CHECK(move_line(s.level, s.raised, i, true));
        s.raised[i / 64] = 0;
        CHECK(move_line(s.level, s.raised, i, false));
        OK(rs_interrupt(&vm, i % 4));
        CHECK(fake.target == i % 4);
    }
    REJECT(rs_interrupt(&vm, 4));
    CHECK(fake.interrupts == 256);
    OK(rs_destroy(&vm));
}

static void image_check(const char *path, bool expected)
{
    g_autofree char *data = NULL;
    size_t size;
    CHECK(g_file_get_contents(path, &data, &size, NULL));
    CHECK(rs_image_valid(data, size) == expected);
    CHECK(!rs_image_valid(data, 31));
    data[size - 1] ^= 1;
    CHECK(!rs_image_valid(data, size));
}

int main(int argc, char **argv)
{
    if (argc == 3) {
        image_check(argv[1], true);
        image_check(argv[2], false);
        puts("PASS pinned_beta2_only");
        test_preflight(argv[1], argv[2]);
        puts("PASS test_preflight");
    } else {
        CHECK(argc == 2 && !strcmp(argv[1], "--no-image"));
        puts("SKIP image checks and image preflight");
    }
    TEST(test_translate_probe);
    TEST(test_capability);
    TEST(test_setup_failure_cleanup);
    TEST(test_registers_and_tables);
    TEST(test_boot_abi);
    TEST(test_racing_cancel_reset_and_stop);
    TEST(test_unacknowledged_cancel);
    TEST(test_split_map_and_rollback);
    TEST(test_ahead_and_reuse);
    TEST(test_plain_memory);
    TEST(test_mov_matrix);
    TEST(test_mov_length);
    TEST(test_bad_mov);
    TEST(test_rom_write);
    TEST(test_rom_instruction_boundary);
    TEST(test_rom_bad_fetch);
    TEST(test_interrupted_mov);
    TEST(test_mov_wins_cancel);
    TEST(test_retry_bound);
    TEST(test_monitor_port);
    TEST(test_interrupts);
    puts("100 rounds x 4 workers, 896 MOVs, 256 SPIs; no WHP calls.");
    return 0;
}
