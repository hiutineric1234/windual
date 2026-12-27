using System;
using System.Drawing;
using System.Linq;

namespace HardwareBar
{
    // A fixed button has one home. The strip and its settings use the same lists.
    internal static class ToolbarGroups
    {
        internal static readonly Item[] Hardware={
            Item.Net,Item.Disk,Item.Ram,Item.Cpu,Item.Gpu,Item.Vram,Item.Heat,Item.Fan
        };
        internal static readonly Item[] Controls={
            Item.Tray,Item.Bluetooth,Item.Wifi,Item.Display,Item.Sound,Item.Eject,Item.Input,Item.Quick,Item.Date
        };
    }

    // These entries are internal panel IDs. They never go to ShellExecute.
    internal sealed class ToolPicker
    {
        public readonly Item Kind;
        public readonly string Name,Icon;
        ToolPicker(Item kind,string name,string icon){Kind=kind;Name=name;Icon=icon;}
        internal static readonly ToolPicker[] All={
            new ToolPicker(Item.Countdown,"Countdown timer","\uE916"),
            new ToolPicker(Item.Clips,"Clipboard history","\uE77F"),
            new ToolPicker(Item.Search,"Find an app","\uE721"),
            new ToolPicker(Item.Music,"Music","\uE8D6"),
            new ToolPicker(Item.Calculator,"Calculator","\uE8EF")
        };
        internal static ToolPicker Find(Item kind){return All.FirstOrDefault(t=>t.Kind==kind);}
        internal static Item Parse(string key)
        {
            var entry=All.FirstOrDefault(t=>t.Kind.ToString()==key);
            return entry==null?Item.None:entry.Kind;
        }
    }

    internal sealed partial class Flyout
    {
        internal Action<Item> SelectTool;
        internal Action<Point> AddApp;
        internal void RefreshPins()
        {
            if(page==Item.AddShortcut || page==Item.Search)Build();
        }
        void AddToBar()
        {
            Header("Shortcuts","\uE710");
            Caption("Built-in tools");
            foreach(var entry in ToolPicker.All)
            {
                bool added=pins.Any(s=>s.Tool==entry.Kind);
                Tile(entry.Name,added?"✓  Added":"＋  Add",()=>{
                    if(SelectTool!=null)SelectTool(entry.Kind);
                },entry.Kind==Item.Calculator?"Math and currency":
                    entry.Kind==Item.Music?"Media apps and local files":null,added,entry.Icon);
                parts.Last().Hint=(added?"Remove shortcut for ":"Add shortcut for ")+entry.Name;
            }
            Caption("Custom shortcut");
            Tile("App, file, folder or website","›",()=>{
                var point=PointToScreen(new Point(Px(W/2),Px(26)));
                Close();
                if(AddApp!=null)AddApp(point);
            },null,false,"\uE8B7");
            Note("Select an added tool to remove it. Right-click a shortcut on the bar to move it.");
        }
    }
}
