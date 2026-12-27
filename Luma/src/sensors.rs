// Additional read-only counters shared by all desktop panels.
use crate::library::wide;
use std::{
    mem::size_of,
    time::{Duration, Instant},
};
use windows::{
    core::PCWSTR,
    Wdk::Graphics::Direct3D::*,
    Win32::{
        Foundation::LUID,
        Graphics::Dxgi::{CreateDXGIFactory1, IDXGIFactory1},
        Storage::FileSystem::{GetDiskFreeSpaceExW, GetDriveTypeW, GetLogicalDrives},
    },
};

#[derive(Clone, Debug, Default)]
pub struct Drive {
    pub letter: char,
    pub total: u64,
    pub free: u64,
}

#[derive(Clone, Debug, Default)]
pub struct Hardware {
    pub temperature: Option<f64>,
    pub fan: Option<f64>,
    pub clock: Option<f64>,
    pub dedicated: Option<f64>,
    pub capacity: Option<f64>,
    pub cores: Vec<(u32, f64)>,
    pub drives: Vec<Drive>,
}

struct Adapter {
    luid: LUID,
    key: String,
    capacity: u64,
}
impl Adapter {
    fn choose() -> Option<Self> {
        unsafe {
            let factory: IDXGIFactory1 = CreateDXGIFactory1().ok()?;
            let mut picked = None;
            for i in 0..32 {
                let Ok(gpu) = factory.EnumAdapters1(i) else {
                    break;
                };
                let Ok(desc) = gpu.GetDesc1() else { continue };
                if desc.Flags & 2 != 0 {
                    continue;
                }
                let luid = desc.AdapterLuid;
                let key = format!(
                    "luid_0x{:08x}_0x{:08x}_phys_0",
                    luid.HighPart as u32, luid.LowPart
                );
                let capacity = desc.DedicatedVideoMemory as u64;
                if picked.as_ref().is_none_or(|d: &Self| d.capacity < capacity) {
                    picked = Some(Self {
                        luid,
                        key,
                        capacity,
                    });
                }
            }
            picked
        }
    }
    fn sensors(&self, out: &mut Hardware) {
        unsafe {
            // Open per sample. Adapter handles become stale after display resets.
            let mut open = D3DKMT_OPENADAPTERFROMLUID {
                AdapterLuid: self.luid,
                hAdapter: 0,
            };
            if D3DKMTOpenAdapterFromLuid(&mut open).is_err() {
                return;
            }
            let h = open.hAdapter;
            let mut board = D3DKMT_ADAPTER_PERFDATA::default();
            let mut query = D3DKMT_QUERYADAPTERINFO {
                hAdapter: h,
                Type: KMTQAITYPE_ADAPTERPERFDATA,
                pPrivateDriverData: std::ptr::from_mut(&mut board).cast(),
                PrivateDriverDataSize: size_of::<D3DKMT_ADAPTER_PERFDATA>() as u32,
            };
            if D3DKMTQueryAdapterInfo(&mut query).is_ok() {
                if (1..1500).contains(&board.Temperature) {
                    out.temperature = Some(board.Temperature as f64 / 10.);
                }
                if board.FanRPM < 30000 && (board.FanRPM > 0 || out.temperature.is_some()) {
                    out.fan = Some(board.FanRPM as f64);
                }
            }
            let mut node = D3DKMT_NODE_PERFDATA::default();
            query.Type = KMTQAITYPE_NODEPERFDATA;
            query.pPrivateDriverData = std::ptr::from_mut(&mut node).cast();
            query.PrivateDriverDataSize = size_of::<D3DKMT_NODE_PERFDATA>() as u32;
            if D3DKMTQueryAdapterInfo(&mut query).is_ok()
                && (1..20_000_000_000).contains(&node.Frequency)
            {
                out.clock = Some(node.Frequency as f64 / 1_000_000.);
            }
            let _ = D3DKMTCloseAdapter(&D3DKMT_CLOSEADAPTER { hAdapter: h });
        }
    }
}

fn fixed_disks() -> Vec<Drive> {
    let mut disks = vec![];
    unsafe {
        let mask = GetLogicalDrives();
        for i in 0..26 {
            if (mask & (1 << i)) == 0 {
                continue;
            }
            let letter = (b'A' + i) as char;
            let root = wide(&format!("{letter}:\\"));
            let path = PCWSTR(root.as_ptr());
            if GetDriveTypeW(path) != 3 {
                continue;
            }
            let (mut total, mut free) = (0, 0);
            if GetDiskFreeSpaceExW(path, None, Some(&mut total), Some(&mut free)).is_ok()
                && total > 0
                && free <= total
            {
                disks.push(Drive {
                    letter,
                    total,
                    free,
                });
            }
        }
    }
    disks
}

pub struct Sensors {
    adapter: Option<Adapter>,
    last_scan: Option<Instant>,
    drives: Vec<Drive>,
}
impl Sensors {
    pub fn new() -> Self {
        Self {
            adapter: Adapter::choose(),
            last_scan: None,
            drives: vec![],
        }
    }
    pub fn sample(&mut self, vram: Vec<(String, f64)>, cpu: Vec<(String, f64)>) -> Hardware {
        let mut hardware = Hardware::default();
        if self
            .last_scan
            .is_none_or(|t| t.elapsed() >= Duration::from_secs(20))
        {
            self.last_scan = Some(Instant::now());
            self.drives = fixed_disks();
            if self
                .adapter
                .as_ref()
                .is_none_or(|a| !vram.iter().any(|(id, _)| id.eq_ignore_ascii_case(&a.key)))
            {
                self.adapter = Adapter::choose();
            }
        }
        hardware.drives = self.drives.clone();
        hardware.cores = cpu
            .into_iter()
            .filter_map(|(key, v)| key.parse().ok().map(|i| (i, v.clamp(0., 100.))))
            .collect();
        hardware.cores.sort_unstable_by_key(|v| v.0);
        if let Some(adapter) = &self.adapter {
            hardware.capacity = (adapter.capacity > 0).then_some(adapter.capacity as f64);
            hardware.dedicated = vram
                .iter()
                .find(|(name, _)| name.eq_ignore_ascii_case(&adapter.key))
                .map(|(_, v)| *v);
            adapter.sensors(&mut hardware);
        } else {
            hardware.dedicated = vram.iter().map(|(_, v)| *v).reduce(f64::max);
        }
        hardware
    }
}
