// SPDX-License-Identifier: GPL-2.0-or-later
//! Windows page-import consistency probe. No partition, disk, guest or GPU work submission.
//! Only the writing thread modifies bytes. The importer should leave them unchanged.
use ash::{ext::external_memory_host, vk};
use std::ffi::CStr;
use std::sync::atomic::{AtomicBool, AtomicU8, AtomicUsize, Ordering::*};
use std::time::{Duration, Instant};
use windows::Win32::{
    Foundation::{CloseHandle, INVALID_HANDLE_VALUE},
    Graphics::{Direct3D::D3D_FEATURE_LEVEL_11_0, Direct3D12::*, Dxgi::*},
    System::Memory::*,
};

// The optional test library links QEMU's vcpu-gate.c with a bounded
// writer loop instead of a hypervisor. The calls run on their owner thread.
#[cfg(feature = "qemu-gate")]
#[link(name = "weims-test-gate")]
unsafe extern "C" {
    fn gate_init();
    fn writer_add();
    fn writer_enter();
    fn writer_leave();
    fn writer_remove();
    fn gate_hold() -> bool;
    fn gate_release() -> bool;
}

const PAGES: usize = 256;
const SIZE: usize = PAGES * 4096;
const OFFSETS: [usize; 4] = [0, 1, 64, 4095];

// Track the expected byte independently. Reading a stale byte must not
// propagate to the next store. The comparisons include a final pass after
// the last import. Counts are observations, not rates per driver access.
fn exercise<T>(label: &str, mut import: impl FnMut() -> T, ptr: usize, repeat: bool) -> [u64; 4] {
    compare(label, &mut import, ptr, repeat, false)
}

fn compare<T>(
    label: &str,
    mut import: impl FnMut() -> T,
    ptr: usize,
    repeat: bool,
    gated: bool,
) -> [u64; 4] {
    let held = (!repeat).then(&mut import);
    let stop = AtomicBool::new(false);
    let passes = AtomicUsize::new(0);
    let (lost, rounds, elapsed, overlap) = std::thread::scope(|s| {
        let writer = s.spawn(|| {
            let mut lost = [0u64; 4];
            let mut expected = 0u8;
            #[cfg(feature = "qemu-gate")]
            if gated {
                unsafe { writer_add() };
            }
            loop {
                #[cfg(feature = "qemu-gate")]
                if gated {
                    unsafe { writer_enter() };
                }
                let done = stop.load(Acquire);
                for i in 0..PAGES {
                    for (j, offset) in OFFSETS.into_iter().enumerate() {
                        let address = (ptr + i * 4096 + offset) as *mut u8;
                        // The section stays mapped until both threads finish.
                        let cell = unsafe { AtomicU8::from_ptr(address) };
                        if cell.load(Relaxed) != expected {
                            lost[j] += 1;
                        }
                        cell.store(expected.wrapping_add(1), Relaxed);
                    }
                }
                expected = expected.wrapping_add(1);
                passes.fetch_add(1, Release);
                #[cfg(feature = "qemu-gate")]
                if gated {
                    unsafe { writer_leave() };
                }
                if done {
                    break;
                }
            }
            #[cfg(feature = "qemu-gate")]
            if gated {
                unsafe { writer_remove() };
            }
            lost
        });
        while passes.load(Acquire) < 2 {
            std::thread::yield_now();
        }
        let start = Instant::now();
        let (mut n, mut overlap) = (0usize, 0usize);
        #[cfg(feature = "qemu-gate")]
        let mut retries = 0usize;
        while start.elapsed() < Duration::from_secs(3) {
            if repeat {
                #[cfg(feature = "qemu-gate")]
                if gated && !unsafe { gate_hold() } {
                    retries += 1;
                    std::thread::sleep(Duration::from_millis(1));
                    continue;
                }
                let before = passes.load(Acquire);
                let handle = import();
                overlap += usize::from(passes.load(Acquire) != before);
                #[cfg(feature = "qemu-gate")]
                if gated {
                    let lasted = unsafe { gate_release() };
                    if !lasted {
                        stop.store(true, Release);
                        panic!("import exceeded the gate hold");
                    }
                }
                drop(handle);
                if gated {
                    // Leave the writer room between imports.
                    std::thread::yield_now();
                }
                n += 1;
            } else {
                std::thread::sleep(Duration::from_millis(2));
            }
        }
        stop.store(true, Release);
        #[cfg(feature = "qemu-gate")]
        if gated {
            println!("{label} deferred={retries}");
        }
        (writer.join().unwrap(), n, start.elapsed(), overlap)
    });
    drop(held);
    println!(
        "{label} ms={} passes={} repeated={rounds} overlapped={overlap} changed={lost:?}",
        elapsed.as_millis(),
        passes.load(Acquire)
    );
    // Prevent the previous run's pattern from being counted by the next run.
    unsafe {
        std::ptr::write_bytes(ptr as *mut u8, 0, SIZE);
    }
    if gated {
        assert!(rounds > 0 && passes.load(Acquire) > 3, "no gated work");
        assert_eq!(overlap, 0, "writer ran during an import");
        assert_eq!(lost, [0; 4], "a gated import changed the section");
    } else if repeat {
        assert!(overlap > 0, "no overlap");
    }
    assert_eq!(lost[1..], [0; 3], "control offset changed");
    if !repeat {
        assert_eq!(lost[0], 0, "unexpected change without a concurrent import");
    }
    lost
}

fn main() {
    // A new, unnamed 1 MiB section, backed only by the page file.
    unsafe {
        let mapping = CreateFileMappingW(
            INVALID_HANDLE_VALUE,
            None,
            PAGE_READWRITE,
            0,
            SIZE as u32,
            None,
        )
        .unwrap();
        let view = MapViewOfFile(mapping, FILE_MAP_ALL_ACCESS, 0, 0, SIZE);
        let ptr = view.Value as usize;
        assert_ne!(ptr, 0);
        println!("pages={PAGES} offsets={OFFSETS:?} host writer, no GPU commands");
        #[cfg(feature = "qemu-gate")]
        gate_init();
        exercise("baseline", || (), ptr, false);

        let loader = std::path::PathBuf::from(std::env::var_os("SystemRoot").unwrap())
            .join("System32/vulkan-1.dll");
        let entry = ash::Entry::load_from(loader).unwrap();
        let app = vk::ApplicationInfo::default().api_version(vk::API_VERSION_1_1);
        let instance = entry
            .create_instance(
                &vk::InstanceCreateInfo::default().application_info(&app),
                None,
            )
            .unwrap();
        let gpu = instance
            .enumerate_physical_devices()
            .unwrap()
            .into_iter()
            .find(|&adapter| {
                let props = instance.get_physical_device_properties(adapter);
                let name = CStr::from_ptr(props.device_name.as_ptr()).to_string_lossy();
                props.vendor_id == 0x10de && name.contains("RTX 4090")
            })
            .expect("expected RTX 4090");
        let mut host = vk::PhysicalDeviceExternalMemoryHostPropertiesEXT::default();
        let mut props = vk::PhysicalDeviceProperties2::default().push_next(&mut host);
        instance.get_physical_device_properties2(gpu, &mut props);
        let info = props.properties;
        println!(
            "Vulkan {} driver={} align={}",
            CStr::from_ptr(info.device_name.as_ptr()).to_string_lossy(),
            info.driver_version,
            host.min_imported_host_pointer_alignment
        );
        assert!(host.min_imported_host_pointer_alignment > 0);
        assert_eq!(
            (ptr | SIZE) % host.min_imported_host_pointer_alignment as usize,
            0
        );
        let family = instance
            .get_physical_device_queue_family_properties(gpu)
            .iter()
            .position(|f| f.queue_flags.contains(vk::QueueFlags::GRAPHICS))
            .unwrap();
        let queues = [vk::DeviceQueueCreateInfo::default()
            .queue_family_index(family as u32)
            .queue_priorities(&[1.])];
        let extensions = [external_memory_host::NAME.as_ptr()];
        let device = instance
            .create_device(
                gpu,
                &vk::DeviceCreateInfo::default()
                    .queue_create_infos(&queues)
                    .enabled_extension_names(&extensions),
                None,
            )
            .unwrap();
        let ext = external_memory_host::Device::new(&instance, &device);
        let ty = vk::ExternalMemoryHandleTypeFlags::HOST_ALLOCATION_EXT;
        let mut bits = vk::MemoryHostPointerPropertiesEXT::default();
        (ext.fp().get_memory_host_pointer_properties_ext)(
            device.handle(),
            ty,
            view.Value,
            &mut bits,
        )
        .result()
        .unwrap();
        let memory = instance.get_physical_device_memory_properties(gpu);
        let index = (0..memory.memory_type_count)
            .find(|&n| {
                bits.memory_type_bits & (1 << n) != 0
                    && memory.memory_types[n as usize].property_flags.contains(
                        vk::MemoryPropertyFlags::HOST_VISIBLE
                            | vk::MemoryPropertyFlags::HOST_COHERENT,
                    )
            })
            .unwrap();
        struct Allocation<'a>(&'a ash::Device, vk::DeviceMemory);
        impl Drop for Allocation<'_> {
            fn drop(&mut self) {
                unsafe {
                    self.0.free_memory(self.1, None);
                }
            }
        }
        let allocate = || {
            let mut import = vk::ImportMemoryHostPointerInfoEXT::default()
                .handle_type(ty)
                .host_pointer(view.Value);
            let request = vk::MemoryAllocateInfo::default()
                .allocation_size(SIZE as u64)
                .memory_type_index(index)
                .push_next(&mut import);
            Allocation(&device, device.allocate_memory(&request, None).unwrap())
        };
        exercise("vulkan-held", allocate, ptr, false);
        exercise("vulkan-import", allocate, ptr, true);
        #[cfg(feature = "qemu-gate")]
        compare("vulkan-gated", allocate, ptr, true, true);
        device.destroy_device(None);
        instance.destroy_instance(None);

        let factory: IDXGIFactory1 = CreateDXGIFactory1().unwrap();
        let adapter = (0..)
            .map_while(|i| factory.EnumAdapters1(i).ok())
            .find(|a| {
                let desc = a.GetDesc1().unwrap();
                desc.VendorId == info.vendor_id
                    && desc.DeviceId == info.device_id
                    && String::from_utf16_lossy(&desc.Description).contains("RTX 4090")
            })
            .expect("same GPU on D3D12");
        let mut d3d: Option<ID3D12Device3> = None;
        D3D12CreateDevice(&adapter, D3D_FEATURE_LEVEL_11_0, &mut d3d).unwrap();
        let d3d = d3d.unwrap();
        println!(
            "D3D12 {}",
            String::from_utf16_lossy(&adapter.GetDesc1().unwrap().Description)
                .trim_end_matches('\0')
        );
        let heap = || {
            d3d.OpenExistingHeapFromAddress::<ID3D12Heap>(view.Value)
                .unwrap()
        };
        exercise("d3d12-held", heap, ptr, false);
        exercise("d3d12-import", heap, ptr, true);
        #[cfg(feature = "qemu-gate")]
        compare("d3d12-gated", heap, ptr, true, true);
        drop(d3d);
        UnmapViewOfFile(view).unwrap();
        CloseHandle(mapping).unwrap();
    }
}
