// SPDX-License-Identifier: GPL-2.0-or-later
// A fixed schedule for the wrap that random histories can miss. This file is a
// child of the unmodified Rootstock pages model in a temporary test crate.
use super::*;

fn finish<T>(task: impl Future<Output = T>) -> T {
    let mut task = core::pin::pin!(task);
    for _ in 0..256 {
        if let Poll::Ready(value) = task.as_mut().poll(&mut Context::from_waker(Waker::noop())) {
            return value;
        }
    }
    panic!("page log reader failed to finish");
}

fn check_wrap(without: &'static str) {
    let run = NUMBERS;
    let mut now = vec![0; KINDS * KIND];
    // Page zero must leave this run. It is the oldest unread log entry.
    now[At::Run(0).index()] = run as u64;
    now[At::Named(0).index()] = NAMED;
    for page in 1..NUMBERS {
        now[At::Life(page).index()] = 1;
    }
    for slot in 0..RING {
        now[At::Log(run, slot).index()] = slot;
    }
    now[At::Head(run).index()] = RING;
    let world = World {
        memory: RefCell::new(Memory {
            now,
            late: vec![VecDeque::new(); 2],
        }),
        rest: RefCell::new(Rest {
            units: vec![None; UNITS],
            lists: vec![BTreeSet::new(); NUMBERS],
            hints: vec![Vec::new(); NUMBERS],
            numbers: vec![false; NUMBERS],
            later: VecDeque::new(),
            parked: Vec::new(),
        }),
        arm: RefCell::new(Cpus::new(BTreeMap::new(), &[(1, 0); 2])),
        said: RefCell::new(Vec::new()),
        programs: vec![(1, 0)],
        steps: Cell::new(0),
        random: Cell::new(1),
        waits: Cell::new(false),
        naps: vec![Cell::new(None); 2],
        cpus: 2,
        runs: true,
        without,
    };
    let cpu = |me| Vcpu {
        world: &world,
        me,
        now: (1, 0),
        set: 0,
        here: None,
        returns: vec![],
        queued: 0,
        quiets: 0,
        used: [0; SETS],
        switches: 0,
        read: [[Some(0); RUNS]; SETS],
    };
    let reader = cpu(0);
    let writer = cpu(1);
    let read = || finish(reader.reads_log(run, None, 1));
    assert!(matches!(read(), Err(Unread::Leaves(0))));

    // Let the actual writer replace slot zero, then stop before publishing head.
    let mut append = core::pin::pin!(writer.log(run, 1));
    for _ in 0..32 {
        assert!(
            append
                .as_mut()
                .poll(&mut Context::from_waker(Waker::noop()))
                .is_pending()
        );
        world.drain(1);
        if world.memory.borrow().now[At::Log(run, 0).index()] == 1 {
            break;
        }
    }
    assert_eq!(world.memory.borrow().now[At::Log(run, 0).index()], 1);
    assert_eq!(world.memory.borrow().now[At::Head(run).index()], RING);
    if without.is_empty() {
        assert!(matches!(read(), Err(Unread::Leaves(0))));
    } else {
        // The model with the strict bound removed misses the overwritten page.
        assert!(matches!(read(), Ok(RING)));
    }
    finish(append);
    world.drain(1);
    assert_eq!(world.memory.borrow().now[At::Head(run).index()], RING + 1);
    assert!(matches!(read(), Err(Unread::Leaves(0))));
}

#[test]
fn full_ring_rechecks_the_overwritten_page_before_the_head_moves() {
    check_wrap("");
    check_wrap("the ring is one short");
}
