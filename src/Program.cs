using System;
using System.IO;
using System.Reflection;

namespace DjiRc
{
    static class Program
    {
        const string ConfigFileName = "dji-rc.ini";

        [STAThread]     // the remap window needs it
        static int Main(string[] args)
        {
#if RC_UI
            var uiArgs = new string[args.Length + 1];
            uiArgs[0] = "ui";
            Array.Copy(args, 0, uiArgs, 1, args.Length);
            args = uiArgs;
#endif
            Options opt;
            try { opt = Options.Parse(args); }
            catch (UsageException e)
            {
                Console.Error.WriteLine(e.Message);
                Console.Error.WriteLine("Run 'dji-rc --help' for the list of commands.");
                return ExitCode.Error;
            }
            if (opt.Help) { Usage(); return ExitCode.Ok; }
            if (opt.Version) { Console.WriteLine("dji-rc " + Assembly.GetExecutingAssembly().GetName().Version.ToString(3)); return ExitCode.Ok; }

            Shutdown.HookConsole();
            try
            {
                return Dispatch(opt);
            }
            catch (Exception e)
            {
                Console.Error.WriteLine();
                Console.Error.WriteLine("error: " + e.Message);
                return ExitCode.Error;
            }
        }

        static int Dispatch(Options opt)
        {
            if (opt.ConfigPath == null) opt.ConfigPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ConfigFileName);
            switch (opt.Command)
            {
                case "selftest": return SelfTest.Run();
                case "ports": return SetupCommands.Ports();
                case "preset": return SetupCommands.Preset(opt.Argument, opt.ConfigPath);
                case "run": return new RunCommand(LoadOrCreate(opt.ConfigPath), opt).Execute();
                case "monitor": return new MonitorCommand(LoadOrCreate(opt.ConfigPath), opt).Execute();
                case "check": return new CheckCommand(LoadOrCreate(opt.ConfigPath), opt).Execute();
                case "learn": return new LearnCommand(LoadOrCreate(opt.ConfigPath), opt).Execute();
                case "ui": return UiCommand.Run(LoadOrCreate(opt.ConfigPath), opt);
                default: throw new UsageException("unknown command '" + opt.Command + "'. Run 'dji-rc --help'.");
            }
        }

        static Config LoadOrCreate(string path)
        {
            if (File.Exists(path)) return Config.Load(path);
            Config cfg = Config.GamepadDefault();
            cfg.Save(path);
            Console.WriteLine("Created " + path);
            return cfg;
        }

        static void Usage()
        {
            Console.WriteLine("dji-rc - use a DJI RC-N1 (Mini 2 / Air 2 / Mavic 3 controller) as a PC game controller");
            Console.WriteLine();
            Console.WriteLine("  dji-rc [run]                       send the controller to Windows until Ctrl+C (default)");
            Console.WriteLine("  dji-rc ui                          open the remap window (picture, per-mode mappings, live preview)");
            Console.WriteLine("  dji-rc preset keyboard | gamepad   replace the mapping file with a ready-made one");
            Console.WriteLine("  dji-rc learn                       press a button on the controller, then choose what it does");
            Console.WriteLine("  dji-rc check                       wait for one stick or button, report its mapping, exit");
            Console.WriteLine("  dji-rc monitor                     show live sticks and raw data from the controller");
            Console.WriteLine("  dji-rc ports                       list DJI devices Windows can see");
            Console.WriteLine("  dji-rc selftest                    check the program without a controller");
            Console.WriteLine();
            Console.WriteLine("  --port COMx       use this serial port instead of auto-detection");
            Console.WriteLine("  --config FILE     mapping file (default: " + ConfigFileName + " next to the program)");
            Console.WriteLine("  --no-pad          run: skip the virtual gamepad, use only key.* and mouse.* targets");
            Console.WriteLine("  --seconds N       run, monitor: stop after N seconds (run beeps at start and stop)");
            Console.WriteLine("  --wait N          check: give up after N seconds without movement (default 60)");
            Console.WriteLine("  --quiet N         check: stop N seconds after the last movement (default 2.5)");
            Console.WriteLine("  --no-probe        monitor, learn: request only the frames listed in the mapping file");
            Console.WriteLine("  --log FILE        monitor: also write the change log to a file");
            Console.WriteLine("  --all             monitor: include stick bytes in the change log");
            Console.WriteLine("  --version         print the version");
        }
    }
}
