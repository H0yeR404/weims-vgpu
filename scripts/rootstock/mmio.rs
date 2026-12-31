// SPDX-License-Identifier: GPL-2.0-or-later
//! Compare an ARM operation completed in Rust with the same operation
//! described by an x86 device exit. All transfers end in test memory.
use super::mov::Mov;
use abi::Boot;
use by_hand::Plain;
use runtime::{Memory, Undone};
use state::Vcpu;

#[repr(C)]
#[derive(Debug, Default, PartialEq)]
struct Bus {
    at: u64,
    value: u64,
    count: u32,
    bytes: u32,
    write: u32,
}

unsafe extern "C" {
    fn weims_transfer(
        bus: *mut Bus,
        bit: u32,
        at: u64,
        data: *mut u64,
        len: u32,
        write: bool,
    ) -> i32;
    #[cfg(stela_client)]
    fn weims_wire(magic: u32, version: u32, doorbell: u32) -> bool;
}

impl Memory for Bus {
    fn read(&mut self, _: &Vcpu, va: u64, to: &mut [u8]) -> Result<(), u64> {
        self.at = va;
        self.count += 1;
        self.bytes = to.len() as u32;
        to.copy_from_slice(&self.value.to_le_bytes()[..to.len()]);
        Ok(())
    }

    fn write(&mut self, _: &Vcpu, va: u64, from: &[u8]) -> Result<(), u64> {
        self.at = va;
        self.count += 1;
        self.bytes = from.len() as u32;
        self.write = 1;
        let mut value = [0; 8];
        value[..from.len()].copy_from_slice(from);
        self.value = u64::from_le_bytes(value);
        Ok(())
    }

    fn exchange(&mut self, _: &Vcpu, _: u64, _: usize, _: u128, _: u128) -> Result<u128, Undone> {
        Err(Undone::Unknown)
    }
}

fn compare(base: u64, scale: u32, write: bool, input: u64, device: u64) -> u64 {
    let boot = Boot {
        low_base: 1 << 40,
        ..Boot::default()
    };
    // STR/LDR B, H, W or X0, [X1, #32]. Identity mapping for this test.
    let word = 0x3900_0020 | (scale << 30) | (u32::from(!write) << 22) | ((32 >> scale) << 10);
    let mut cpu = Box::new(Vcpu::RESET);
    cpu.cpu.x[..2].copy_from_slice(&[input, base]);
    let mut reference = Bus {
        value: device,
        ..Bus::default()
    };
    by_hand::access(&mut cpu, word, &mut reference).unwrap();
    assert_eq!(reference.at, base + 32);
    assert_eq!(reference.count, 1);
    assert_eq!(reference.bytes, 1 << scale);
    assert_eq!(reference.write, u32::from(write));

    let op = Plain::of(&a64::decode(word)).unwrap();
    let arm = op.address(base, 0);
    let at = boot.guest_physical(arm);
    assert_eq!(boot.arm_physical(at), arm);
    // The monitor uses plain MOV between a register and [rsi] or [rdi].
    let opcode = 0x88 | u8::from(scale != 0) | (u8::from(!write) << 1);
    let mut code = Vec::new();
    if scale == 1 {
        code.push(0x66);
    } else if scale == 3 {
        code.push(0x48);
    }
    code.extend([opcode, if write { 7 } else { 6 }]);
    let mov = Mov::of(&code).unwrap();
    assert_eq!(mov.len, code.len() as u64);
    assert_eq!(mov.write, op.writes());
    assert_eq!(mov.bytes as usize, op.bytes());
    let mut data = if write { mov.written(input) } else { 0 };
    let mut bus = Bus {
        value: device,
        ..Bus::default()
    };
    // SAFETY: both objects live across this synchronous call, data is eight
    // bytes and the C side rejects any larger transfer.
    let rc = unsafe {
        weims_transfer(
            &mut bus,
            boot.low_base.trailing_zeros(),
            at,
            &mut data,
            mov.bytes,
            mov.write,
        )
    };
    assert_eq!(rc, 0);
    assert_eq!(bus, reference);
    if write {
        assert_eq!(cpu.cpu.x[0], input);
        bus.value
    } else {
        let result = op.loaded(mov.read(0, data));
        assert_eq!(result, cpu.cpu.x[0]);
        result
    }
}

#[test]
fn device_access_keeps_address_size_bytes_and_one_side_effect() {
    for scale in 0..=3 {
        for base in [0, 0x5fff_0000, 0xffff_ffd8, 0xffff_ffe0, 0x2_0000_0000] {
            for value in [0, 0x8877_6655_4433_2211, u64::MAX] {
                let masked = value & (u64::MAX >> (64 - (8 << scale)));
                assert_eq!(compare(base, scale, true, value, !value), masked);
                assert_eq!(compare(base, scale, false, !value, value), masked);
            }
        }
    }
}

#[test]
fn ordered_or_paired_io_cannot_take_the_plain_access_shortcut() {
    // LDAR, STLR, LDP and STP. Splitting an ordered or paired operation
    // into independent device exits could repeat a consuming read.
    for word in [0x88df_fc20, 0x889f_fc20, 0xa940_0820, 0xa900_0820] {
        assert!(Plain::of(&a64::decode(word)).is_none());
    }
}

#[cfg(stela_client)]
#[test]
fn stela_bar_registers_and_shared_memory_agree_with_the_wire() {
    use std::ptr::NonNull;
    use stela_reims::device::Registers;
    use stela_reims::mmio::{MappedRegion, MappedRegisters};
    use stela_reims::ring::Memory;
    use stela_reims::wire::{MAGIC, VERSION, reg};

    // SAFETY: the arguments are plain values from the independent client.
    assert!(unsafe { weims_wire(MAGIC, VERSION, reg::DOORBELL as u32) });
    let mut bar0 = [0u32; 1024];
    let mut bar2 = [0u64; 512];
    // SAFETY: distinct, zeroed and aligned test pages. Each is accessed
    // only through its wrapper while that wrapper exists.
    let registers = unsafe { MappedRegisters::new(NonNull::from(&mut bar0).cast()) };
    let region = unsafe { MappedRegion::new(NonNull::from(&mut bar2).cast(), 4096) };
    let bytes = compare(0x1_1000_0000, 3, true, 0x1234_5678_9abc_def0, 0);
    region.store_u64_release(32, bytes);
    registers.write32(
        reg::DOORBELL,
        compare(0x6800_0000, 2, true, 0x1_0000_0003, 0) as u32,
    );
    assert_eq!(registers.read32(reg::DOORBELL), 3);
    assert_eq!(
        compare(0x1_1000_0000, 3, false, 0, region.load_u64_acquire(32)),
        bytes
    );
}
