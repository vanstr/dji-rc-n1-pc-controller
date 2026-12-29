using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace DjiRc
{
    /// <summary>Small console helpers shared by the commands.</summary>
    static class Ui
    {
        /// <summary>Elapsed time as "[  3.214]".</summary>
        public static string Stamp(Stopwatch sw)
        {
            return "[" + (sw.ElapsedMilliseconds / 1000.0).ToString("0.000").PadLeft(7) + "]";
        }

        /// <summary>Overwrites the current console line, or prints a normal line when output goes to a file.</summary>
        public static void StatusLine(string text)
        {
            if (Console.IsOutputRedirected)
            {
                Console.WriteLine(text);
                return;
            }
            int width = Math.Max(20, Console.WindowWidth - 1);
            if (text.Length > width) text = text.Substring(0, width);
            Console.Write("\r" + text.PadRight(width));
        }

        /// <summary>Writes a line padded to the full width, so that it erases what was there before.</summary>
        public static void WriteRow(string text, int width)
        {
            if (text.Length > width) text = text.Substring(0, width);
            Console.WriteLine(text.PadRight(width));
        }

        public static void Beep(int hz, int ms)
        {
            try { Console.Beep(hz, ms); }
            catch (Exception) { /* no sound device: the beep is only a convenience */ }
        }

        public static string Join(IEnumerable<string> items, string separator = " ")
        {
            return string.Join(separator, new List<string>(items).ToArray());
        }
    }
}
