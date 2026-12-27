use crate::{app_feed::Subscriber, library::wide};
use std::{
    collections::{HashMap, VecDeque},
    mem::size_of,
    sync::mpsc::{self, Receiver, SyncSender},
    time::{Duration, Instant},
};
use windows::{
    core::PCWSTR,
    Win32::{
        Foundation::FILETIME,
        System::{
            Performance::*,
            SystemInformation::{GlobalMemoryStatusEx, MEMORYSTATUSEX},
            Threading::GetSystemTimes,
        },
    },
};

#[derive(Debug, Default, Clone)]
pub struct Sample {
    pub extra: crate::sensors::Hardware,
    pub cpu: Option<f64>,
    pub ram: Option<f64>,
    pub total: f64,
    pub gpu: Option<f64>,
    pub down: Option<f64>,
    pub up: Option<f64>,
    pub read: Option<f64>,
    pub write: Option<f64>,
}
impl Sample {
    pub fn values(&self) -> [Option<f64>; 6] {
        [
            self.cpu,
            self.ram,
            self.gpu,
            self.down,
            self.up,
            self.read.zip(self.write).map(|(r, w)| r + w),
        ]
    }
}
pub fn bytes(n: f64) -> String {
    let mut sample = n;
    let mut unit = "B";
    for next in ["KB", "MB", "GB", "TB"] {
        if sample < 1024.0 {
            break;
        }
        sample /= 1024.0;
        unit = next;
    }
    if sample >= 100.0 || unit == "B" {
        format!("{sample:.0} {unit}")
    } else {
        format!("{sample:.1} {unit}")
    }
}
pub const LABELS: [&str; 6] = ["CPU", "Memory", "GPU", "Download", "Upload", "Disk I/O"];
pub fn formatted(i: usize, n: Option<f64>) -> String {
    match n {
        Some(x) if i < 3 => format!("{x:.0}%"),
        Some(x) => format!("{}/s", bytes(x)),
        None => "—".into(),
    }
}
fn as_ticks(f: FILETIME) -> u64 {
    ((f.dwHighDateTime as u64) << 32) | f.dwLowDateTime as u64
}
use crate::top_apps::{AppLoad, PerApp};
struct Sampler {
    processes: Option<PerApp>,
    apps: Option<Vec<AppLoad>>,
    query: PDH_HQUERY,
    counters: [PDH_HCOUNTER; 7],
    sensors: crate::sensors::Sensors,
    cpu: Option<(u64, u64)>,
    last: Option<Instant>,
}
impl Drop for Sampler {
    fn drop(&mut self) {
        if !self.query.is_invalid() {
            unsafe {
                PdhCloseQuery(self.query);
            }
        }
    }
}
impl Sampler {
    fn new() -> Self {
        let mut s = Self {
            processes: None,
            apps: None,
            query: PDH_HQUERY::default(),
            counters: Default::default(),
            sensors: crate::sensors::Sensors::new(),
            cpu: None,
            last: None,
        };
        unsafe {
            if PdhOpenQueryW(PCWSTR::null(), 0, &mut s.query) == 0 {
                for (i, key) in [
                    r"\GPU Engine(*)\Utilization Percentage",
                    r"\Network Interface(*)\Bytes Received/sec",
                    r"\Network Interface(*)\Bytes Sent/sec",
                    r"\PhysicalDisk(*)\Disk Read Bytes/sec",
                    r"\PhysicalDisk(*)\Disk Write Bytes/sec",
                    r"\GPU Adapter Memory(*)\Dedicated Usage",
                    r"\Processor(*)\% Processor Time",
                ]
                .iter()
                .enumerate()
                {
                    PdhAddEnglishCounterW(
                        s.query,
                        PCWSTR(wide(key).as_ptr()),
                        0,
                        &mut s.counters[i],
                    );
                }
            }
        }
        s
    }
    fn instances(&self, i: usize) -> Vec<(String, f64)> {
        counter_instances(self.counters[i], PDH_FMT_DOUBLE)
    }
}
pub(crate) fn counter_instances(counter: PDH_HCOUNTER, format: PDH_FMT) -> Vec<(String, f64)> {
    let mut values = Vec::new();
    if counter.is_invalid() {
        return values;
    }
    unsafe {
        let (mut size, mut count) = (0, 0);
        PdhGetFormattedCounterArrayW(counter, format, &mut size, &mut count, None);
        if !(1..=4_194_304).contains(&size) {
            return values;
        }
        let mut storage = vec![0u64; size.div_ceil(8) as usize];
        let items = storage.as_mut_ptr().cast::<PDH_FMT_COUNTERVALUE_ITEM_W>();
        if PdhGetFormattedCounterArrayW(counter, format, &mut size, &mut count, Some(items)) != 0
            || count as usize * size_of::<PDH_FMT_COUNTERVALUE_ITEM_W>() > storage.len() * 8
        {
            return values;
        }
        for v in std::slice::from_raw_parts(items, count as usize) {
            let f = v.FmtValue.Anonymous.doubleValue;
            if v.FmtValue.CStatus < 2 && f.is_finite() && f >= 0.0 && !v.szName.is_null() {
                values.push((v.szName.to_string().unwrap_or_default(), f));
            }
        }
    }
    values
}

impl Sampler {
    fn sample(&mut self, with_apps: bool) -> Sample {
        self.apps = None;
        if !with_apps {
            self.processes = None;
        }
        let mut s = Sample::default();
        let warm = self
            .last
            .is_some_and(|last| last.elapsed() < Duration::from_secs(4));
        self.last = Some(Instant::now());
        unsafe {
            let mut m = MEMORYSTATUSEX {
                dwLength: size_of::<MEMORYSTATUSEX>() as u32,
                ..Default::default()
            };
            if GlobalMemoryStatusEx(&mut m).is_ok() && m.ullTotalPhys > 0 {
                s.total = m.ullTotalPhys as f64;
                s.ram = Some(100.0 * (1.0 - m.ullAvailPhys as f64 / s.total));
            }
            let (mut idle, mut kernel, mut user) = (
                FILETIME::default(),
                FILETIME::default(),
                FILETIME::default(),
            );
            if GetSystemTimes(Some(&mut idle), Some(&mut kernel), Some(&mut user)).is_ok() {
                let total = as_ticks(kernel) + as_ticks(user);
                let idle = as_ticks(idle);
                if let Some((i, t)) = self.cpu.replace((idle, total)) {
                    if warm && idle >= i && total > t {
                        s.cpu = Some(
                            (100.0 * (1.0 - (idle - i) as f64 / (total - t) as f64))
                                .clamp(0.0, 100.0),
                        );
                    }
                }
            }
            if self.query.is_invalid() || PdhCollectQueryData(self.query) != 0 || !warm {
                return s;
            }
        }
        let mut loads = HashMap::new();
        let engines = self.instances(0);
        if with_apps {
            self.apps = Some(
                self.processes
                    .get_or_insert_with(PerApp::new)
                    .sample(&engines),
            );
        }
        for (key, v) in engines {
            if let Some((_, engine)) = key.split_once("_luid_") {
                *loads
                    .entry(engine.split('#').next().unwrap().to_owned())
                    .or_insert(0.0) += v;
            }
        }
        s.gpu = loads
            .values()
            .copied()
            .reduce(f64::max)
            .map(|n| n.min(100.0));
        let total = |i: usize| {
            self.instances(i)
                .into_iter()
                .filter(|(name, _)| !name.starts_with('_'))
                .map(|(_, v)| v)
                .reduce(|a, b| a + b)
        };
        s.down = total(1);
        s.up = total(2);
        s.read = total(3);
        s.write = total(4);
        s.extra = self.sensors.sample(self.instances(5), self.instances(6));
        s
    }
}
pub struct Live {
    pub samples: VecDeque<Sample>,
    pub apps: Option<Vec<AppLoad>>,
    pub toolbar: Option<Subscriber>,
    kick: SyncSender<(bool, Option<Subscriber>)>,
    inbox: Receiver<(Sample, Option<Vec<AppLoad>>)>,
    last: Instant,
}
impl Live {
    pub fn new() -> Self {
        let (kick, receiver) = mpsc::sync_channel::<(bool, Option<Subscriber>)>(1);
        let (tx, inbox) = mpsc::sync_channel(2);
        std::thread::spawn(move || {
            let mut reader = Sampler::new();
            while let Ok((with_apps, toolbar)) = receiver.recv() {
                let sample = reader.sample(with_apps || toolbar.is_some_and(|s| s.current()));
                if let (Some(subscriber), Some(rows)) = (toolbar, &reader.apps) {
                    subscriber.publish(rows);
                }
                let _ = tx.try_send((sample, reader.apps.take()));
            }
        });
        let _ = kick.try_send((false, None));
        Self {
            samples: VecDeque::new(),
            apps: None,
            toolbar: None,
            kick,
            inbox,
            last: Instant::now(),
        }
    }
    pub fn poll(&mut self, with_apps: bool) {
        if !with_apps {
            self.apps = None;
        }
        let gap = self.last.elapsed() > Duration::from_secs(4);
        if gap {
            self.samples.clear();
        }
        while let Ok((s, apps)) = self.inbox.try_recv() {
            if gap {
                continue;
            }
            if self.samples.len() >= 60 {
                self.samples.pop_front();
            }
            if with_apps {
                self.apps = apps;
            }
            self.samples.push_back(s);
        }
        self.last = Instant::now();
        let _ = self
            .kick
            .try_send((with_apps, self.toolbar.filter(Subscriber::current)));
    }
    pub fn latest(&self) -> Sample {
        self.samples.back().cloned().unwrap_or_default()
    }
}
#[test]
fn live_sample() {
    let mut probe = Sampler::new();
    probe.sample(false);
    std::thread::sleep(Duration::from_millis(1100));
    let s = probe.sample(false);
    println!("Device sample {s:?}");
    assert!(s.cpu.is_some() && s.ram.is_some_and(|v| (0.0..=100.).contains(&v)));
    for v in s.values().into_iter().flatten() {
        assert!(v.is_finite() && v >= 0.0)
    }
}
