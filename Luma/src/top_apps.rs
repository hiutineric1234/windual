//! On-demand per-app performance counters. The names live only in memory.
use crate::{library::wide, usage::counter_instances};
use std::collections::HashMap;
use windows::{core::PCWSTR, Win32::System::Performance::*};

#[derive(Default, Clone, Debug)]
pub struct AppLoad {
    pub name: String,
    pub count: usize,
    pub values: [Option<f64>; 3],
}
pub fn caption(name: &str) -> String {
    match name.to_lowercase().as_str() {
        "chrome" => "Chrome".into(),
        "chatgpt" => "ChatGPT".into(),
        "whatsapp" | "whatsapp.root" => "WhatsApp".into(),
        "calculatorapp" => "Calculator".into(),
        "notepad" => "Notepad".into(),
        "mspaint" => "Paint".into(),
        "winstore.app" => "Microsoft Store".into(),
        "ms-teams" => "Teams".into(),
        "steamwebhelper" => "Steam".into(),
        "msedge" => "Edge".into(),
        "firefox" => "Firefox".into(),
        "explorer" => "File Explorer".into(),
        "hardwarebar" | "windual" | "luma" | "windualcapture" => "Windual".into(),
        "dwm" => "Desktop Window Manager".into(),
        "svchost" => "Service Host".into(),
        "code" => "VS Code".into(),
        "windowsterminal" => "Terminal".into(),
        other => {
            let mut s = other.chars();
            s.next()
                .map(|c| c.to_uppercase().to_string() + s.as_str())
                .unwrap_or_default()
        }
    }
}
impl AppLoad {
    pub fn display(&self, column: usize) -> String {
        match self.values[column] {
            None => "—".into(),
            Some(x) if column == 1 => crate::usage::bytes(x),
            Some(x) if x > 0.0 && x < 0.05 => "<0.1%".into(),
            Some(x) => format!("{x:.1}%"),
        }
    }
}
pub fn ranked(rows: &[AppLoad], column: usize, limit: usize) -> Vec<&AppLoad> {
    let mut entries: Vec<_> = rows
        .iter()
        .filter(|row| row.values[column].is_some())
        .collect();
    entries.sort_unstable_by(|a, b| {
        b.values[column]
            .partial_cmp(&a.values[column])
            .unwrap_or(std::cmp::Ordering::Equal)
            .then_with(|| {
                b.values[1]
                    .partial_cmp(&a.values[1])
                    .unwrap_or(std::cmp::Ordering::Equal)
            })
            .then_with(|| a.name.cmp(&b.name))
    });
    entries.truncate(limit);
    entries
}

pub struct PerApp {
    query: PDH_HQUERY,
    counters: [PDH_HCOUNTER; 3],
    last: HashMap<String, u32>,
}
impl Drop for PerApp {
    fn drop(&mut self) {
        if !self.query.is_invalid() {
            unsafe {
                PdhCloseQuery(self.query);
            }
        }
    }
}
impl PerApp {
    pub fn new() -> Self {
        let mut reader = Self {
            query: Default::default(),
            counters: Default::default(),
            last: HashMap::new(),
        };
        unsafe {
            for category in ["Process V2", "Process"] {
                if PdhOpenQueryW(PCWSTR::null(), 0, &mut reader.query) != 0 {
                    break;
                }
                let pid = if category == "Process V2" {
                    "Process ID"
                } else {
                    "ID Process"
                };
                let ok = [pid, "% Processor Time", "Working Set - Private"]
                    .iter()
                    .enumerate()
                    .all(|(i, name)| {
                        let path = wide(&format!(r"\{category}(*)\{name}"));
                        PdhAddEnglishCounterW(
                            reader.query,
                            PCWSTR(path.as_ptr()),
                            0,
                            &mut reader.counters[i],
                        ) == 0
                    });
                if ok {
                    break;
                }
                PdhCloseQuery(reader.query);
                reader.query = Default::default();
                reader.counters = Default::default();
            }
        }
        reader
    }
    pub fn sample(&mut self, engines: &[(String, f64)]) -> Vec<AppLoad> {
        if self.query.is_invalid() || unsafe { PdhCollectQueryData(self.query) } != 0 {
            self.last.clear();
            return Vec::new();
        }
        let ids: HashMap<_, _> = counter_instances(self.counters[0], PDH_FMT_DOUBLE)
            .into_iter()
            .filter(|(n, v)| *v > 0. && *v <= u32::MAX as f64 && !n.eq_ignore_ascii_case("_total"))
            .map(|(n, v)| (n, v as u32))
            .collect();
        // PDH_FMT_NOCAP100 lets a process consume more than one logical CPU.
        let cpu = counter_instances(self.counters[1], PDH_FMT(PDH_FMT_DOUBLE.0 | 0x8000))
            .into_iter()
            .collect();
        let memory = counter_instances(self.counters[2], PDH_FMT_DOUBLE)
            .into_iter()
            .collect();
        let processors = std::thread::available_parallelism()
            .map(usize::from)
            .unwrap_or(1)
            .max(1);
        let result = group(&ids, &self.last, &cpu, &memory, engines, processors);
        self.last = ids;
        result
    }
}

fn group(
    ids: &HashMap<String, u32>,
    prior: &HashMap<String, u32>,
    cpu: &HashMap<String, f64>,
    memory: &HashMap<String, f64>,
    engines: &[(String, f64)],
    processors: usize,
) -> Vec<AppLoad> {
    let mut by_name = HashMap::<String, usize>::new();
    let mut by_pid = HashMap::new();
    let mut rows = Vec::<AppLoad>::new();
    for (instance, pid) in ids {
        if *pid == 0 || by_pid.contains_key(pid) {
            continue;
        }
        let Some(bytes) = memory.get(instance) else {
            continue;
        };
        let base = instance
            .rsplit_once(':')
            .filter(|(_, p)| p.parse() == Ok(*pid))
            .or_else(|| {
                instance
                    .rsplit_once('#')
                    .filter(|(_, p)| p.parse::<u32>().is_ok())
            })
            .map_or(instance.as_str(), |(name, _)| name);
        if base.is_empty() {
            continue;
        }
        let mut key = base.to_lowercase();
        if matches!(key.as_str(), "hardwarebar" | "luma" | "windualcapture") {
            key = "windual".into();
        }
        let index = *by_name.entry(key).or_insert_with(|| {
            rows.push(AppLoad {
                name: caption(base),
                count: 0,
                values: [
                    (!prior.is_empty()).then_some(0.),
                    Some(0.),
                    (!engines.is_empty()).then_some(0.),
                ],
            });
            rows.len() - 1
        });
        by_pid.insert(*pid, index);
        let row = &mut rows[index];
        row.count += 1;
        *row.values[1].get_or_insert(0.) += *bytes;
        if prior.get(instance) == Some(pid) {
            if let Some(time) = cpu.get(instance) {
                let val = row.values[0].get_or_insert(0.);
                *val = (*val + time / processors as f64).min(100.);
            }
        }
    }
    let mut shares = HashMap::new();
    for (instance, value) in engines {
        if *value <= 0. {
            continue;
        }
        let Some((pid, key)) = instance
            .strip_prefix("pid_")
            .and_then(|n| n.split_once("_luid_"))
        else {
            continue;
        };
        let Some(index) = pid.parse::<u32>().ok().and_then(|id| by_pid.get(&id)) else {
            continue;
        };
        let amount = shares
            .entry((*index, key.split('#').next().unwrap_or(key)))
            .or_insert(0.);
        *amount += value;
        let peak = rows[*index].values[2].get_or_insert(0.);
        *peak = (*peak).max(*amount).min(100.);
    }
    rows
}

#[test]
fn grouped_counters_are_normalized_and_ranked() {
    let ids = HashMap::from([
        ("chrome:2".into(), 2),
        ("Chrome:3".into(), 3),
        ("paint:4".into(), 4),
    ]);
    let cpu = HashMap::from([
        ("chrome:2".into(), 160.),
        ("Chrome:3".into(), 40.),
        ("paint:4".into(), 80.),
    ]);
    let memory = HashMap::from([
        ("chrome:2".into(), 50.),
        ("Chrome:3".into(), 30.),
        ("paint:4".into(), 110.),
    ]);
    let rows = group(
        &ids,
        &ids,
        &cpu,
        &memory,
        &[
            ("pid_2_luid_gpu0_eng_1".into(), 3.),
            ("pid_3_luid_gpu0_eng_1".into(), 5.),
            ("pid_3_luid_gpu0_eng_2".into(), 6.),
        ],
        4,
    );
    let first = ranked(&rows, 0, 3)[0];
    assert_eq!(first.count, 2);
    assert_eq!(first.values, [Some(50.), Some(80.), Some(8.)]);
    assert_eq!(ranked(&rows, 1, 1)[0].name, "Paint");
    assert_eq!(ranked(&rows, 2, 1)[0].name, "Chrome");
}
#[test]
fn windual_components_share_a_usage_row() {
    let ids: HashMap<String, u32> = HashMap::from([
        ("Luma:34".into(), 34),
        ("Windual:57".into(), 57),
        ("WindualCapture#1".into(), 91),
    ]);
    let values = ids.keys().map(|name| (name.clone(), 2.)).collect();
    let rows = group(&ids, &ids, &values, &values, &[], 2);
    assert_eq!(rows.len(), 1);
    assert_eq!(rows[0].name, "Windual");
    assert_eq!(rows[0].count, 3);
    assert_eq!(rows[0].values, [Some(3.), Some(6.), None]);
}

#[test]
fn windows_counters_report_real_apps() {
    let mut p = PerApp::new();
    let old = p.sample(&[]);
    std::thread::sleep(std::time::Duration::from_millis(350));
    let new = p.sample(&[]);
    assert!(!old.is_empty() && new.iter().any(|row| row.values[1].unwrap_or_default() > 0.));
    assert!(new
        .iter()
        .any(|row| row.values[0].is_some_and(|value| (0.0..=100.).contains(&value))));
}
