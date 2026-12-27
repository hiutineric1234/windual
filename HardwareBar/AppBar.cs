using System;
using System.Drawing;
using System.Runtime.InteropServices;

namespace HardwareBar
{
    internal enum BarEdge { Left = 0, Top = 1, Right = 2 }

    // One instance per toolbar HWND. The owning form moves itself to the returned
    // rectangle, queues ABN_POSCHANGED work, and calls Release before destruction.
    internal sealed class AppBar
    {
        public const int Callback = 0x8000 + 0x3B9; // WM_APP + private offset
        public static readonly int TaskbarCreated = RegisterWindowMessage("TaskbarCreated");

        const uint NewBar = 0, Remove = 1, QueryPos = 2, SetPos = 3, Activate = 6, WindowPosChanged = 9;
        [StructLayout(LayoutKind.Sequential)]
        struct Data
        {
            public uint Size;
            public IntPtr Window;
            public uint Message;
            public BarEdge Edge;
            public int Left, Top, Right, Bottom;
            public IntPtr Param;

            public Rectangle Bounds
            {
                get { return Rectangle.FromLTRB(Left, Top, Right, Bottom); }
                set { Left = value.Left; Top = value.Top; Right = value.Right; Bottom = value.Bottom; }
            }
        }

        [DllImport("shell32.dll")]
        static extern UIntPtr SHAppBarMessage(uint message, ref Data data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern int RegisterWindowMessage(string name);
        [DllImport("user32.dll")]
        static extern IntPtr GetActiveWindow();

        static readonly uint DataSize = (uint)Marshal.SizeOf(typeof(Data));
        IntPtr owner;
        bool placing, notifying;
        Rectangle lastRequest, lastQuery, committed;
        BarEdge lastEdge;
        public bool Registered { get { return owner != IntPtr.Zero; } }

        public Rectangle Dock(IntPtr hwnd, Rectangle monitorBounds, BarEdge edge, int thickness)
        {
            if (placing) return committed;
            if (hwnd == IntPtr.Zero || monitorBounds.Width <= 0 || monitorBounds.Height <= 0 || thickness <= 0)
            {
                Release();
                return Rectangle.Empty;
            }

            // The virtual desktop has signed coordinates. Start from the full
            // monitor, since WorkingArea may already exclude our own reservation.
            Rectangle request = monitorBounds;
            thickness = Math.Min(thickness, edge == BarEdge.Top ? request.Height : request.Width);
            if (edge == BarEdge.Top) request.Height = thickness;
            else
            {
                if (edge == BarEdge.Right) request.X = monitorBounds.Right - thickness;
                request.Width = thickness;
            }

            placing = true;
            try
            {
                if (owner != hwnd) Release();
                var data = new Data { Size = DataSize, Window = hwnd, Message = Callback };
                if (!Registered)
                {
                    if (SHAppBarMessage(NewBar, ref data) == UIntPtr.Zero) return request;
                    owner = hwnd;
                }
                data.Edge = edge;
                data.Bounds = request;
                if (SHAppBarMessage(QueryPos, ref data) == UIntPtr.Zero) return Fallback(request);
                switch (edge)
                {
                    case BarEdge.Top: data.Bottom = data.Top + thickness; break;
                    case BarEdge.Left: data.Right = data.Left + thickness; break;
                    case BarEdge.Right: data.Left = data.Right - thickness; break;
                }
                var proposed = data.Bounds;
                if (!Valid(proposed, monitorBounds)) return Fallback(request);

                // ABM_SETPOS broadcasts ABN_POSCHANGED to all bars. Re-query
                // other bars' changes, but never re-commit an unchanged result.
                if (edge == lastEdge && request == lastRequest &&
                    (proposed == lastQuery || proposed == committed)) return committed;
                if (SHAppBarMessage(SetPos, ref data) == UIntPtr.Zero || !Valid(data.Bounds, monitorBounds))
                    return Fallback(request);
                lastEdge = edge;
                lastRequest = request;
                lastQuery = proposed;
                committed = data.Bounds;
                return committed;
            }
            finally { placing = false; }
        }

        static bool Valid(Rectangle rect, Rectangle monitor)
        {
            return rect.Width > 0 && rect.Height > 0 && monitor.Contains(rect);
        }

        Rectangle Fallback(Rectangle request)
        {
            Release();
            return request;
        }

        public void Notify(int message)
        {
            if (!Registered || placing || notifying || (message != 0x0006 && message != 0x0047)) return;
            var data = new Data { Size = DataSize, Window = owner };
            if (message == 0x0006 && GetActiveWindow() == owner) data.Param = new IntPtr(1);
            notifying = true;
            try { SHAppBarMessage(message == 0x0006 ? Activate : WindowPosChanged, ref data); }
            finally { notifying = false; }
        }

        public void Release()
        {
            if (!Registered) return;
            var data = new Data { Size = DataSize, Window = owner };
            owner = IntPtr.Zero;
            lastRequest = lastQuery = committed = Rectangle.Empty;
            SHAppBarMessage(Remove, ref data);
        }
    }
}
