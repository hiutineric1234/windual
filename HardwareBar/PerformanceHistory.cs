using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace HardwareBar
{
    // Both samples and chart reads belong to the UI thread. Keep just the
    // numerical values, independent of later changes to the current Reading.
    internal sealed class PerformanceHistory
    {
        internal const double Window = 60;
        internal const double Gap = 7.5; // Longest normal refresh is five seconds.

        struct Sample
        {
            public double At, Cpu, Ram, Gpu, Vram, Heat, Fan, Down, Up, Read, Write;
        }
        internal struct Point
        {
            public double Age, First, Second;
        }

        // Room for the controller's fastest possible cadence, even during warmup.
        readonly Sample[] ring = new Sample[128];
        readonly Func<double> seconds;
        int next, count;

        public PerformanceHistory() : this(() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency) {}
        internal PerformanceHistory(Func<double> elapsedSeconds) { seconds = elapsedSeconds; }

        static double Valid(double n)
        {
            return n >= 0 && !double.IsInfinity(n) ? n : double.NaN;
        }
        static double Percent(double used, double total)
        {
            if (!(total > 0) || double.IsInfinity(total)) return double.NaN;
            return Math.Min(100, Valid(used) / total * 100);
        }
        public void Add(Reading reading)
        {
            if (reading == null) return;
            ring[next] = new Sample {
                At = seconds(),
                Cpu = Math.Min(100, Valid(reading.Cpu)), Ram = Percent(reading.Ram, reading.Total),
                Gpu = Math.Min(100, Valid(reading.Gpu)), Vram = Percent(reading.Vram, reading.Capacity),
                Heat = Valid(reading.Heat), Fan = Valid(reading.Fan),
                Down = Valid(reading.Down), Up = Valid(reading.Up),
                Read = Valid(reading.Read), Write = Valid(reading.Write)
            };
            next = (next + 1) % ring.Length;
            count = Math.Min(count + 1, ring.Length);
        }

        // Real elapsed time preserves the shape of a trace across cadence changes.
        internal List<Point> Series(Item metric)
        {
            double now = seconds();
            var points = new List<Point>(count);
            for (int i = count; i > 0; --i)
            {
                Sample s = ring[(next + ring.Length - i) % ring.Length];
                double age = now - s.At;
                if (age > Window || age < 0) continue;
                var p = new Point { Age = age, Second = double.NaN };
                switch (metric)
                {
                    case Item.Cpu: p.First = s.Cpu; break;
                    case Item.Ram: p.First = s.Ram; break;
                    case Item.Gpu: p.First = s.Gpu; break;
                    case Item.Vram: p.First = s.Vram; break;
                    case Item.Heat: p.First = s.Heat; break;
                    case Item.Fan: p.First = s.Fan; break;
                    case Item.Net: p.First = s.Down; p.Second = s.Up; break;
                    case Item.Disk: p.First = s.Read; p.Second = s.Write; break;
                    default: return points;
                }
                points.Add(p);
            }
            return points;
        }
    }
}
