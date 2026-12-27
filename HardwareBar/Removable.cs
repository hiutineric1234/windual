using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;

namespace HardwareBar
{
    // Call from a worker. All enumeration is read-only. Only Eject requests removal.
    internal static class Removable
    {
        public sealed class Drive
        {
            public string Name, Id, Detail;
            internal string InterfacePath;
        }

        const string Storage = @"root\Microsoft\Windows\Storage";
        const uint UsbBus = 7, NoSuchNode = 13, RemovableFlag = 4;

        public static List<Drive> List()
        {
            var result = new List<Drive>();
            try
            {
                using (var query = new ManagementObjectSearcher(Storage,
                    "SELECT Number,Path,FriendlyName,BusType,NumberOfPartitions,IsOffline,IsBoot,IsSystem," +
                    "BootFromDisk,IsClustered FROM MSFT_Disk WHERE BusType=7"))
                using (var disks = query.Get())
                foreach (ManagementObject disk in disks)
                using (disk)
                {
                    try
                    {
                        Drive drive = Inspect(disk);
                        if (drive != null) result.Add(drive);
                    }
                    catch (Exception) { } // Hot-unplug or incomplete storage information. Omit this disk.
                }
            }
            catch (Exception) { result.Clear(); }
            return result;
        }

        static Drive Inspect(ManagementObject disk)
        {
            // Fail closed on missing fields. One disk can contain many letters or hidden volumes.
            if (Convert.ToUInt32(disk["BusType"]) != UsbBus || Convert.ToUInt32(disk["NumberOfPartitions"]) != 1 ||
                !Equals(disk["IsOffline"], false) || !Equals(disk["IsBoot"], false) ||
                !Equals(disk["IsSystem"], false) || !Equals(disk["IsClustered"], false) ||
                !Equals(disk["BootFromDisk"], false)) return null;

            string path = disk["Path"] as string;
            uint node;
            if (!UsbParent(path, out node)) return null;

            string number = ((uint)disk["Number"]).ToString(CultureInfo.InvariantCulture);
            using (var query = new ManagementObjectSearcher(Storage,
                "SELECT DriveLetter,AccessPaths,Size,IsBoot,IsSystem,IsOffline,IsHidden FROM MSFT_Partition WHERE DiskNumber=" + number))
            using (var partitions = query.Get())
            {
                if (partitions.Count != 1) return null;
                foreach (ManagementObject part in partitions)
                using (part)
                {
                    if (!Equals(part["IsBoot"], false) || !Equals(part["IsSystem"], false) ||
                        !Equals(part["IsOffline"], false) || !Equals(part["IsHidden"], false)) return null;
                    char letter = Char.ToUpperInvariant(Convert.ToChar(part["DriveLetter"]));
                    if (letter < 'A' || letter > 'Z') return null;
                    string root = letter + @":\";
                    if (String.Equals(root, Path.GetPathRoot(Environment.SystemDirectory), StringComparison.OrdinalIgnoreCase))
                        return null;

                    // Require one letter and one stable volume GUID. Skip any extra mount points.
                    var mounts = part["AccessPaths"] as string[];
                    if (mounts == null || mounts.Length != 2) return null;
                    string volume = null;
                    bool hasLetter = false;
                    foreach (var mount in mounts)
                    {
                        if (String.Equals(mount, root, StringComparison.OrdinalIgnoreCase)) hasLetter = true;
                        else if (mount.StartsWith(@"\\?\Volume{", StringComparison.OrdinalIgnoreCase)) volume = mount;
                    }
                    if (!hasLetter || volume == null) return null;
                    var liveVolume = new StringBuilder(64);
                    if (!GetVolumeNameForVolumeMountPointW(root, liveVolume, liveVolume.Capacity) ||
                        !String.Equals(volume, liveVolume.ToString(), StringComparison.OrdinalIgnoreCase)) return null;
                    string name = (disk["FriendlyName"] as string ?? "").Trim();
                    return new Drive {
                        Name = (name.Length == 0 ? "USB drive" : name) + " (" + letter + ":)",
                        Detail = "USB storage   ·   " + (Convert.ToDouble(part["Size"]) / 1073741824.0).ToString("0.#") + " GiB",
                        InterfacePath = path, Id = path + "|" + volume + "|" + letter
                    };
                }
            }
            return null;
        }

        // Walk exactly one level from disk to its USB mass-storage controller.
        // Never target a hub, composite parent, nonremovable port or multi-LUN reader.
        static bool UsbParent(string path, out uint node)
        {
            node = 0;
            if (String.IsNullOrEmpty(path)) return false;
            var instanceId = new PropertyKey { Format = new Guid("78C34FC8-104A-4ACA-9EA4-524D52996E57"), Id = 256 };
            var diskId = new StringBuilder(256);
            uint length = 512, type, disk, first, sibling;
            if (CM_Get_Device_Interface_PropertyW(path, ref instanceId, out type, diskId, ref length, 0) != 0 ||
                type != 18 || diskId.Length == 0 || CM_Locate_DevNodeW(out disk, diskId.ToString(), 0) != 0 ||
                CM_Get_Parent(out node, disk, 0) != 0 || CM_Get_Child(out first, node, 0) != 0 ||
                first != disk || CM_Get_Sibling(out sibling, first, 0) != NoSuchNode) return false;

            var parentId = new StringBuilder(256);
            if (CM_Get_Device_IDW(node, parentId, parentId.Capacity, 0) != 0 ||
                !parentId.ToString().StartsWith(@"USB\VID_", StringComparison.OrdinalIgnoreCase) ||
                parentId.ToString().IndexOf("&MI_", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            uint caps;
            length = 4;
            if (ReadCaps(node, 0x10, out type, out caps, ref length, 0) != 0 || type != 4 ||
                (caps & RemovableFlag) == 0) return false;
            var service = new StringBuilder(64);
            length = 128;
            if (ReadService(node, 5, out type, service, ref length, 0) != 0 || type != 1) return false;
            return String.Equals(service.ToString(), "USBSTOR", StringComparison.OrdinalIgnoreCase) ||
                   String.Equals(service.ToString(), "UASPStor", StringComparison.OrdinalIgnoreCase);
        }

        // The caller obtains confirmation first. A fresh lookup guards against drive-letter reuse.
        public static string Eject(string id)
        {
            const string changed = "Drive unavailable or changed. Refresh the list and try again.";
            if (String.IsNullOrEmpty(id)) return changed;
            try
            {
                var drive = List().Find(d => String.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase));
                uint node, veto;
                if (drive == null || !UsbParent(drive.InterfacePath, out node)) return changed;
                // A non-null veto name suppresses the system dialog. Respect every veto.
                var name = new StringBuilder(260);
                uint status = CM_Request_Device_EjectW(node, out veto, name, name.Capacity, 0);
                if (status == 0) return "Safe to remove " + drive.Name + ".";
                if (veto >= 2 && veto <= 5)
                    return "Drive in use. Close open files and try again.";
                if (veto == 12 || status == 0x33)
                    return "Windows denied access. Use Safely Remove Hardware in the taskbar.";
                if (veto == 13) return changed;
                return "Windows blocked removal. Leave the drive connected and try again.";
            }
            catch (Exception) { return "Removal not confirmed. Leave the drive connected."; }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct PropertyKey { public Guid Format; public uint Id; }
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
        static extern bool GetVolumeNameForVolumeMountPointW(string path, StringBuilder volume, int size);
        [DllImport("cfgmgr32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
        static extern uint CM_Get_Device_Interface_PropertyW(string path, ref PropertyKey property, out uint type,
            StringBuilder value, ref uint bytes, uint flags);
        [DllImport("cfgmgr32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
        static extern uint CM_Locate_DevNodeW(out uint node, string instance, uint flags);
        [DllImport("cfgmgr32.dll")]
        static extern uint CM_Get_Parent(out uint parent, uint child, uint flags);
        [DllImport("cfgmgr32.dll")]
        static extern uint CM_Get_Child(out uint child, uint parent, uint flags);
        [DllImport("cfgmgr32.dll")]
        static extern uint CM_Get_Sibling(out uint sibling, uint node, uint flags);
        [DllImport("cfgmgr32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
        static extern uint CM_Get_Device_IDW(uint node, StringBuilder id, int size, uint flags);
        [DllImport("cfgmgr32.dll", EntryPoint="CM_Get_DevNode_Registry_PropertyW", ExactSpelling=true)]
        static extern uint ReadCaps(uint node, uint prop, out uint type, out uint value, ref uint bytes, uint flags);
        [DllImport("cfgmgr32.dll", EntryPoint="CM_Get_DevNode_Registry_PropertyW", CharSet=CharSet.Unicode, ExactSpelling=true)]
        static extern uint ReadService(uint node, uint prop, out uint type, StringBuilder value, ref uint bytes, uint flags);
        [DllImport("cfgmgr32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
        static extern uint CM_Request_Device_EjectW(uint node, out uint veto, StringBuilder name, int size, uint flags);
    }
}
