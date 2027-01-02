// SPDX-License-Identifier: GPL-2.0-or-later
//! Process-local tests of QEMU's producer and Rootstock's receiver.
use abi::Shared;
use el1::psci::{Call, Power, hvc};
use gic::{Cpu, Frame, Gic, Kicks, Numbering, REDISTRIBUTOR_SIZE, Signal, Spi};
use state::Vcpu;
use std::sync::atomic::Ordering;

mod mmio;
#[path = "../../sources/rootstock/crates/run-vm/src/mov.rs"]
mod mov;

unsafe extern "C" {
    fn weims_mpidr(cpu: u32, linear: bool) -> u64;
    fn weims_pulse(s: *mut Shared, spi: u32) -> bool;
    fn weims_line(s: *mut Shared, spi: u32, high: bool) -> bool;
}

#[test]
fn qemu_mpidrs_match_vmapple_and_legacy_clusters() {
    for numbering in [Numbering::InARow, Numbering::By16] {
        check_cpu_on(numbering);
    }
}

fn check_cpu_on(numbering: Numbering) {
    const LIMIT: usize = 32;
    let cpus = [const { Cpu::new() }; LIMIT];
    let gic = Gic::new(&cpus, &[]).unwrap().numbered(numbering);
    let mut caller = Box::new(Vcpu::RESET);
    let mut target = Box::new(Vcpu::RESET);
    el1::set_state(&mut caller, 5, [0, 0]).unwrap();
    let power: [_; LIMIT] = std::array::from_fn(|i| Power::new(i == 0));
    caller.cpu.x[0] = 0x8400_0000;
    assert_eq!(hvc(&mut caller, 0, numbering, &power), Call::Done);
    assert_eq!(caller.cpu.x[0], 0x0001_0001); // PSCI 1.1
    for number in 0..LIMIT {
        // SAFETY: the pure QEMU affinity function takes a valid CPU index.
        let mpidr = unsafe { weims_mpidr(number as u32, numbering == Numbering::InARow) };
        assert_eq!(mpidr, u64::from(gic.numbering().affinity(number)));
        if number == 0 {
            continue;
        }
        let entry = 0x1_0010_0000 + (number as u64 * 0x4000);
        let opaque = 0xabcd_0000_0000_0000 | mpidr;
        caller.cpu.x[..4].copy_from_slice(&[0xc400_0003, mpidr, entry, opaque]);
        assert_eq!(hvc(&mut caller, 0, numbering, &power), Call::Wake(number));
        let (pc, x0) = power[number].orders().unwrap();
        let machine = el1::Machine {
            number,
            gic: &gic,
            now: 0,
            identity: el1::Identity {
                pa_bits: 40,
                numbering,
                wide: false,
                counter_hz: 24_000_000,
                midr: el1::identity::MIDR,
                code_line: 64,
                absent: el1::Absent::default(),
                before: None,
            },
        };
        let _ = el1::reset(&mut target, &machine, pc, x0);
        assert_eq!(el1::pstate(&target) & 0xf, 5); // EL1h
        assert_eq!((target.cpu.pc, target.cpu.x[0]), (entry, opaque));
    }
}

const CPUS: usize = 4;
const SPIS: usize = 256;
const DIST: Frame = Frame::Distributor;
const REDIST: Frame = Frame::Redistributors;

#[test]
fn vmapple_counter_and_tsc_deadlines_round_in_opposite_directions() {
    use el1::timer::{count, scale, tsc};
    let mut cpu = Box::new(Vcpu::RESET);
    let shown = &mut cpu.shown;
    for hz in [1_000_000_000, 2_419_200_146, 3_200_000_000, 5_000_000_000] {
        shown.cntvct_mul = scale(24_000_000, hz);
        shown.cntvct_offset = 13;
        // The multiplier is truncated to 32 fractional bits.
        let second = count(shown, hz) - 13;
        assert!((23_999_998..=24_000_000).contains(&second));
        for ticks in [1, 24, 480, 2_400, 24_000, 400_000, 800_000, 24_000_000] {
            let deadline = 13 + ticks;
            let first = tsc(shown, deadline);
            assert!(count(shown, first - 1) < deadline);
            assert_eq!(count(shown, first), deadline);
        }
    }
}

fn controller<'a>(cpus: &'a [Cpu], spis: &'a [Spi]) -> Gic<'a> {
    let gic = Gic::new(cpus, spis).unwrap();
    for cpu in 0..CPUS {
        let base = cpu as u32 * REDISTRIBUTOR_SIZE;
        let _ = gic.write(REDIST, base + 0x14, 4, 0).unwrap();
        let _ = gic.write(REDIST, base + 0x10080, 4, 1 << 27).unwrap();
        let _ = gic.write(REDIST, base + 0x10100, 4, 1 << 27).unwrap();
        let _ = gic.write_register(cpu, 0xc230, 0xf0).unwrap(); // ICC_PMR_EL1
        let _ = gic.write_register(cpu, 0xc667, 1).unwrap(); // ICC_IGRPEN1_EL1
    }
    for word in 1..=8 {
        let _ = gic.write(DIST, 0x80 + 4 * word, 4, 0xffff_ffff).unwrap();
        let _ = gic.write(DIST, 0x100 + 4 * word, 4, 0xffff_ffff).unwrap();
    }
    let _ = gic.write(DIST, 0, 4, 2).unwrap();
    gic
}

fn consume(gic: &Gic<'_>, shared: &Shared, word: usize) -> Kicks {
    gic.move_lines(word, &shared.level[word], &shared.raised[word])
}

#[test]
fn vmapple_edge_and_level_irqs_cross_the_c_rust_boundary() {
    let cpus = [const { Cpu::new() }; CPUS];
    let spis = [const { Spi::new() }; SPIS];
    let gic = controller(&cpus, &spis);
    let mut shared = Shared::default();
    // vmapple routes its 128 GICv2m MSI lines to SPIs 128..256.
    for intid in (160..288).step_by(16) {
        let _ = gic
            .write(DIST, 0xc00 + intid / 16 * 4, 4, 0xaaaa_aaaa)
            .unwrap();
    }
    for spi in 0..SPIS {
        let cpu = spi % CPUS;
        let id = (spi + 32) as u64;
        let word = spi / 64;
        let _ = gic
            .write(DIST, 0x6000 + 8 * id as u32, 8, cpu as u64)
            .unwrap();
        let raised = if spi >= 128 {
            // SAFETY: exclusive, aligned repr(C) Shared and an in-range SPI.
            unsafe { weims_pulse(&mut shared, spi as u32) }
        } else {
            // SAFETY: the same buffer and range as above.
            unsafe { weims_line(&mut shared, spi as u32, true) }
        };
        assert!(raised);
        assert_eq!(consume(&gic, &shared, word), Kicks(1 << cpu));
        assert_eq!(shared.raised[word].load(Ordering::SeqCst), 0);
        // The monitor checks the signal before entering the handler and again
        // after IAR. The GIC coalesces kicks until the CPU checks the line.
        assert_eq!(gic.signal(cpu), Some(Signal::Irq));
        assert_eq!(gic.acknowledge(cpu, 1), id);
        assert_eq!(gic.signal(cpu), None);
        if spi < 128 {
            // A level still high at EOI has to be presented again.
            assert_eq!(gic.end(cpu, 1, id), Kicks(1 << cpu));
            assert_eq!(gic.signal(cpu), Some(Signal::Irq));
            assert_eq!(gic.acknowledge(cpu, 1), id);
            assert_eq!(gic.signal(cpu), None);
            // SAFETY: clearing the same in-range level on the same buffer.
            assert!(unsafe { weims_line(&mut shared, spi as u32, false) });
            let _ = consume(&gic, &shared, word);
        }
        assert_eq!(gic.end(cpu, 1, id), Kicks::NONE);
        assert_eq!(gic.signal(cpu), None);
        assert_eq!(gic.acknowledge(cpu, 1), 1023);
    }
}

#[test]
fn timer_ppi_is_private_to_each_vcpu() {
    let cpus = [const { Cpu::new() }; CPUS];
    let spis = [const { Spi::new() }; SPIS];
    let gic = controller(&cpus, &spis);
    for cpu in 0..CPUS {
        assert_eq!(gic.set_ppi(cpu, 27, true), Kicks(1 << cpu));
        assert_eq!(gic.acknowledge((cpu + 1) % CPUS, 1), 1023);
        assert_eq!(gic.acknowledge(cpu, 1), 27);
        let _ = gic.set_ppi(cpu, 27, false);
        let _ = gic.end(cpu, 1, 27);
        assert_eq!(gic.signal(cpu), None);
    }
}

#[test]
fn masked_timer_and_ipi_wait_for_the_right_cpu() {
    let cpus = [const { Cpu::new() }; CPUS];
    let spis = [const { Spi::new() }; SPIS];
    let gic = controller(&cpus, &spis);
    for cpu in 0..CPUS {
        let base = cpu as u32 * REDISTRIBUTOR_SIZE;
        let bits = (1 << 27) | (1 << 3);
        let _ = gic.write(REDIST, base + 0x10080, 4, bits).unwrap();
        let _ = gic.write(REDIST, base + 0x10100, 4, bits).unwrap();
    }
    let _ = gic.write_register(2, 0xc230, 0).unwrap();
    assert_eq!(gic.set_ppi(2, 27, true), Kicks::NONE);
    assert_eq!(gic.send(0, (3 << 24) | 0b1100, true), Kicks(1 << 3));
    assert_eq!(gic.signal(0), None);
    assert_eq!(gic.signal(1), None);
    assert_eq!(gic.signal(2), None);
    assert_eq!(gic.acknowledge(3, 1), 3);
    let _ = gic.end(3, 1, 3);
    assert_eq!(gic.signal(3), None);
    let _ = gic.write_register(2, 0xc230, 0xf0).unwrap();
    assert_eq!(gic.signal(2), Some(Signal::Irq));
    assert_eq!(gic.acknowledge(2, 1), 3);
    let _ = gic.end(2, 1, 3);
    assert_eq!(gic.acknowledge(2, 1), 27);
    let _ = gic.set_ppi(2, 27, false);
    let _ = gic.end(2, 1, 27);
    assert_eq!(gic.signal(2), None);
}

#[test]
fn psci_cpu_on_preserves_the_entry_and_full_context() {
    let mut vcpu = Box::new(Vcpu::RESET);
    el1::set_state(&mut vcpu, 5, [0, 0]).unwrap(); // EL1h
    let power: [_; CPUS] = std::array::from_fn(|i| Power::new(i == 0));
    for cpu in 1..CPUS {
        let entry = 0x1_0000_4000 + (cpu as u64 * 0x4000);
        let context = 0xffff_0000_0000_0000 | cpu as u64;
        vcpu.cpu.x[..4].copy_from_slice(&[0xc400_0003, cpu as u64, entry, context]);
        assert_eq!(
            hvc(&mut vcpu, 0, Numbering::InARow, &power),
            Call::Wake(cpu)
        );
        assert_eq!(vcpu.cpu.x[0], 0);
        // The first start still owns the opaque 64-bit argument.
        vcpu.cpu.x[..4].copy_from_slice(&[0xc400_0003, cpu as u64, 0x8000, 0]);
        assert_eq!(hvc(&mut vcpu, 0, Numbering::InARow, &power), Call::Done);
        assert_eq!(vcpu.cpu.x[0] as i64, -5); // ON_PENDING
        assert_eq!(power[cpu].orders(), Some((entry, context)));
        assert_eq!(power[cpu].orders(), None);
        vcpu.cpu.x[0] = 0xc400_0003;
        assert_eq!(hvc(&mut vcpu, 0, Numbering::InARow, &power), Call::Done);
        assert_eq!(vcpu.cpu.x[0] as i64, -4); // ALREADY_ON
    }
}

#[test]
fn psci_rejects_bad_starts_and_distinguishes_power_events() {
    let mut vcpu = Box::new(Vcpu::RESET);
    el1::set_state(&mut vcpu, 5, [0, 0]).unwrap();
    let power: [_; CPUS] = std::array::from_fn(|i| Power::new(i == 0));
    for (target, entry, error, expected) in
        [(4, 0x1000, -2, Call::NoCpu(4)), (1, 0x1002, -9, Call::Done)]
    {
        vcpu.cpu.x[..4].copy_from_slice(&[0xc400_0003, target, entry, 0]);
        assert_eq!(hvc(&mut vcpu, 0, Numbering::InARow, &power), expected);
        assert_eq!(vcpu.cpu.x[0] as i64, error);
        assert_eq!(power[1].orders(), None);
    }
    // These are return values from an in-process HVC decoder only.
    for (function, expected) in [
        (0x8400_0002, Call::Off),
        (0x8400_0008, Call::SystemOff),
        (0x8400_0009, Call::SystemReset),
    ] {
        vcpu.cpu.x[0] = function;
        assert_eq!(hvc(&mut vcpu, 0, Numbering::InARow, &power), expected);
    }
}
