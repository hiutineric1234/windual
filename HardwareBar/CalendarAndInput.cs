using System;
using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace HardwareBar
{
    internal sealed partial class Flyout
    {
        // Null follows local midnight. Once a day is picked, preserve it across clock ticks.
        DateTime? calendarDate;
        string keyboardError;

        static void MonthArrow(Graphics g, Rectangle r, int direction, Color color)
        {
            int x = r.Left + r.Width / 2, y = r.Top + r.Height / 2;
            using (var pen = new Pen(color, 1.8f))
                g.DrawLines(pen, new[] {
                    new Point(x - 2*direction, y - 5), new Point(x + 3*direction, y),
                    new Point(x - 2*direction, y + 5)
                });
        }

        void Calendar()
        {
            DateTime now = DateTime.Now, today = now.Date;
            DateTime picked = calendarDate ?? today;
            DateTime first = new DateTime(picked.Year, picked.Month, 1);
            CultureInfo locale = CultureInfo.CurrentCulture;
            if (!(locale.DateTimeFormat.Calendar is GregorianCalendar))
                locale = CultureInfo.InvariantCulture;
            var format = locale.DateTimeFormat;
            int start = (int)format.FirstDayOfWeek;
            int offset = (7 + (int)first.DayOfWeek - start) % 7;
            string time = now.ToString(seconds ? "HH:mm:ss" : "HH:mm", CultureInfo.InvariantCulture);

            Block(46, (g, r, hover) => {
                Label(g, time, new Rectangle(r.X + 2, r.Y, 123, r.Height), 25, Mint);
                Label(g, now.ToString("dddd", locale), new Rectangle(r.X + 125, r.Y + 2, 196, 20),
                      14, Ink, StringAlignment.Far);
                Label(g, now.ToString("d", locale), new Rectangle(r.X + 125, r.Y + 22, 196, 18),
                      12, Sub, StringAlignment.Far);
            });

            const int TodayX = 179, PreviousX = 251, NextX = 289;
            Block(38, (g, r, hover) => {
                Label(g, first.ToString("Y", locale), new Rectangle(r.X + 2, r.Y, TodayX - 4, 38), 15, Ink);
                Rectangle reset = new Rectangle(r.X + TodayX, r.Y + 3, 65, 32);
                Fill(g, reset, 8, hover ? Bright : Card);
                Label(g, "Today", reset, 13, Blue, StringAlignment.Center);
                foreach (int dir in new[] { -1, 1 })
                {
                    var button = new Rectangle(r.X + (dir < 0 ? PreviousX : NextX), r.Y + 3, 34, 32);
                    Fill(g, button, 8, hover ? Bright : Card);
                    MonthArrow(g, button, dir, Ink);
                }
            }, p => {
                if (p.X < TodayX) return;
                if (p.X < PreviousX) calendarDate = null;
                else
                {
                    int step = p.X < NextX ? -1 : 1;
                    if ((step < 0 && first.Year == 1 && first.Month == 1) ||
                        (step > 0 && first.Year == 9999 && first.Month == 12)) return;
                    calendarDate = picked.AddMonths(step);
                }
                Build();
            });

            // A fixed six-week grid keeps the panel at the same anchor when paging.
            const int LeftPad = 8, TopPad = 33, Column = 44, Row = 34;
            Block(278, (g, r, hover) => {
                Fill(g, r, 10, Card);
                for (int col = 0; col < 7; col++)
                {
                    var day = (DayOfWeek)((start + col) % 7);
                    Label(g, format.GetAbbreviatedDayName(day),
                          new Rectangle(r.X + LeftPad + col*Column, r.Y + 6, Column, 25),
                          11.5f, Sub, StringAlignment.Center);
                }
                for (int i = 0; i < 42; i++)
                {
                    DateTime date;
                    if (!GridDate(first, i - offset, out date)) continue;
                    var cell = new Rectangle(r.X + LeftPad + i%7*Column, r.Y + TopPad + i/7*Row, Column, Row);
                    Color color = date.Month == first.Month ? Ink : Color.FromArgb(126, Sub);
                    var marker = new Rectangle(cell.X + 7, cell.Y + 2, 30, 30);
                    if (date == picked)
                    {
                        Fill(g, marker, 15, date == today ? Mint : Blue);
                        color = Strip.Base;
                    }
                    else if (date == today)
                    {
                        color = Mint;
                        using (var pen = new Pen(Mint, 1.4f)) g.DrawEllipse(pen, marker);
                    }
                    Label(g, date.Day.ToString(locale), cell, 13, color, StringAlignment.Center);
                }
                using (var divider = new Pen(Bright))
                    g.DrawLine(divider, r.Left + 14, r.Bottom - 36, r.Right - 14, r.Bottom - 36);
                Label(g, picked.ToString("D", locale), new Rectangle(r.X + 10, r.Bottom - 35, r.Width - 20, 33),
                      12, picked == today ? Mint : Blue, StringAlignment.Center);
            }, p => {
                int x = p.X - LeftPad, y = p.Y - TopPad;
                if (x < 0 || y < 0 || x >= 7*Column || y >= 6*Row) return;
                DateTime date;
                if (!GridDate(first, (y/Row)*7 + x/Column - offset, out date)) return;
                calendarDate = date == today ? (DateTime?)null : date;
                Build();
            });
            External("Date & time settings", "ms-settings:dateandtime");
        }

        static bool GridDate(DateTime first, int offset, out DateTime result)
        {
            long ticks = first.Ticks + offset*TimeSpan.TicksPerDay;
            bool valid = ticks >= 0 && ticks <= DateTime.MaxValue.Ticks;
            result = valid ? new DateTime(ticks) : DateTime.MinValue;
            return valid;
        }

        // Query the input layout of the app that owned focus before the panel opened.
        // Request a change only on that thread. Do not broadcast or synthesize keys.
        static class InputTarget
        {
            [StructLayout(LayoutKind.Sequential)]
            struct ThreadInfo
            {
                public int Size, Flags;
                public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
                public int Left, Top, Right, Bottom;
            }

            [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr window, IntPtr process);
            [DllImport("user32.dll")] public static extern IntPtr GetKeyboardLayout(uint thread);
            [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint thread, ref ThreadInfo info);
            [DllImport("user32.dll")] static extern bool IsChild(IntPtr parent, IntPtr child);
            [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr window);
            [DllImport("user32.dll", CharSet = CharSet.Unicode)]
            static extern bool PostMessage(IntPtr window, uint message, IntPtr flags, IntPtr layout);

            public static bool Change(IntPtr window, uint thread, IntPtr layout)
            {
                if (thread == 0 || GetWindowThreadProcessId(window, IntPtr.Zero) != thread) return false;
                var info = new ThreadInfo { Size = Marshal.SizeOf(typeof(ThreadInfo)) };
                IntPtr target = window;
                if (GetGUIThreadInfo(thread, ref info) && info.Focus != IntPtr.Zero &&
                    IsChild(window, info.Focus) && GetWindowThreadProcessId(info.Focus, IntPtr.Zero) == thread)
                    target = info.Focus;
                const uint WM_INPUTLANGCHANGEREQUEST = 0x0050;
                return PostMessage(target, WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, layout);
            }
        }

        void Keyboard()
        {
            uint thread = foreground == IntPtr.Zero ? 0 : InputTarget.GetWindowThreadProcessId(foreground, IntPtr.Zero);
            IntPtr current = thread == 0 ? IntPtr.Zero : InputTarget.GetKeyboardLayout(thread);
            Caption("Keyboard layouts");
            int count = 0;
            try
            {
                foreach (InputLanguage language in InputLanguage.InstalledInputLanguages)
                {
                    IntPtr layout = language.Handle;
                    string title, detail;
                    try { title = language.Culture.DisplayName; }
                    catch (ArgumentException) { title = "Keyboard " + (count + 1); }
                    try { detail = language.LayoutName; }
                    catch (Exception) { detail = null; }
                    bool active = layout == current;
                    Action change = delegate {
                        if (!InputTarget.Change(foreground, thread, layout))
                        {
                            keyboardError = "Windows could not switch the layout for this app.";
                            Build();
                            return;
                        }
                        Close();
                        InputTarget.SetForegroundWindow(foreground);
                    };
                    Tile(title, active ? "Active" : "", thread == 0 ? null : change, detail, active);
                    count++;
                }
            }
            catch (System.ComponentModel.Win32Exception) { }
            if (count == 0) Note("Windows did not report any keyboard layouts.");
            else if (thread == 0) Note("Select an app first, then reopen this panel.");
            else if (keyboardError != null) Note(keyboardError);
            External("Language settings", "ms-settings:regionlanguage");
        }
    }
}
