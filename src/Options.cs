using System;
using System.Globalization;

namespace DjiRc
{
    /// <summary>The command line was wrong; the message says how.</summary>
    sealed class UsageException : Exception
    {
        public UsageException(string message) : base(message) { }
    }

    /// <summary>Parsed command line.</summary>
    sealed class Options
    {
        public string Command = "run";
        public string Argument;             // second word, e.g. the preset name
        public string Port;                 // null = auto-detect
        public string ConfigPath;           // null = dji-rc.ini next to the program
        public string LogPath;
        public bool Probe = true;
        public bool NoPad;
        public bool AllBytes;
        public bool Help;
        public bool Version;
        public int Seconds;                 // 0 = no limit
        public int WaitSeconds = 60;
        public double QuietSeconds = 2.5;

        public static Options Parse(string[] args)
        {
            var o = new Options();
            bool haveCommand = false;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                switch (a)
                {
                    case "-h":
                    case "--help":
                    case "help": o.Help = true; break;
                    case "--version": o.Version = true; break;
                    case "--port": o.Port = Value(args, ref i); break;
                    case "--config": o.ConfigPath = Value(args, ref i); break;
                    case "--log": o.LogPath = Value(args, ref i); break;
                    case "--seconds": o.Seconds = Whole(args, ref i); break;
                    case "--wait": o.WaitSeconds = Whole(args, ref i); break;
                    case "--quiet": o.QuietSeconds = Number(args, ref i); break;
                    case "--no-probe": o.Probe = false; break;
                    case "--no-pad": o.NoPad = true; break;
                    case "--all": o.AllBytes = true; break;
                    default:
                        if (a.StartsWith("-")) throw new UsageException("unknown option " + a);
                        if (!haveCommand) { o.Command = a.ToLowerInvariant(); haveCommand = true; }
                        else if (o.Argument == null) o.Argument = a.ToLowerInvariant();
                        else throw new UsageException("unexpected '" + a + "'");
                        break;
                }
            }
            return o;
        }

        static string Value(string[] args, ref int i)
        {
            if (i + 1 >= args.Length) throw new UsageException(args[i] + " needs a value");
            return args[++i];
        }

        static int Whole(string[] args, ref int i)
        {
            string name = args[i];
            int v;
            if (!int.TryParse(Value(args, ref i), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) || v < 0)
                throw new UsageException(name + " needs a whole number of seconds");
            return v;
        }

        static double Number(string[] args, ref int i)
        {
            string name = args[i];
            double v;
            if (!double.TryParse(Value(args, ref i), NumberStyles.Float, CultureInfo.InvariantCulture, out v) || v < 0)
                throw new UsageException(name + " needs a number of seconds");
            return v;
        }
    }
}
