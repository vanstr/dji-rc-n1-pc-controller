using System;
using System.Threading;

namespace DjiRc
{
    /// <summary>Process exit codes.</summary>
    static class ExitCode
    {
        public const int Ok = 0;
        public const int Error = 1;
        public const int NoGamepadDriver = 2;
    }

    /// <summary>DUML frame ids ("command set/command id", hex) this program relies on.</summary>
    static class Frames
    {
        public const byte RcCommandSet = 0x06;
        public const byte SimulatorModeSet = 0x24;

        /// <summary>Channel values: sticks and gimbal wheel.</summary>
        public const string Channels = "06/01";

        /// <summary>Detection info: buttons and the flight-mode switch.</summary>
        public const string Detection = "06/27";

        /// <summary>Acknowledgement of the simulator-mode request; carries no input.</summary>
        public const string SimulatorModeAck = "06/24";
    }

    /// <summary>One process-wide stop request, set by Ctrl+C or by a timer.</summary>
    static class Shutdown
    {
        static volatile bool requested;
        static volatile string reason = "not requested";

        public static bool Requested { get { return requested; } }
        public static string Reason { get { return reason; } }

        public static void Request(string why)
        {
            if (requested) return;
            reason = why;
            requested = true;
        }

        /// <summary>Turns Ctrl+C into a stop request so that keys and the virtual pad are released first.</summary>
        public static void HookConsole()
        {
            Console.CancelKeyPress += delegate(object sender, ConsoleCancelEventArgs e)
            {
                e.Cancel = true;
                Request("Ctrl+C");
            };
        }

        public static void After(int seconds, string why)
        {
            var timer = new Thread(delegate()
            {
                Thread.Sleep(seconds * 1000);
                Request(why);
            });
            timer.IsBackground = true;
            timer.Name = "stop-timer";
            timer.Start();
        }
    }
}
