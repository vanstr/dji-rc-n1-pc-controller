using System;
using System.Collections.Generic;
using System.IO;

namespace DjiRc
{
    /// <summary>Small commands that need no controller session: ports and preset.</summary>
    static class SetupCommands
    {
        public static int Ports()
        {
            List<PortInfo> devices = RcLink.FindPorts();
            if (devices.Count == 0)
            {
                Console.WriteLine("No DJI USB device found.");
                return ExitCode.Error;
            }
            foreach (PortInfo device in devices)
                Console.WriteLine((device.Com ?? "  -  ").PadRight(6) + " " + device.Name + "   [" + device.PnpId + "]");
            Console.WriteLine("Virtual gamepad driver (ViGEmBus): " + (ViGEmPad.BusPresent() ? "installed" : "NOT installed"));
            return ExitCode.Ok;
        }

        /// <summary>Replaces the mapping file with a built-in one, keeping the old file as .bak.</summary>
        public static int Preset(string name, string configPath)
        {
            Config preset;
            if (name == "keyboard") preset = Config.KeyboardDefault();
            else if (name == "gamepad") preset = Config.GamepadDefault();
            else throw new UsageException("use: dji-rc preset keyboard   or   dji-rc preset gamepad");

            if (File.Exists(configPath)) File.Copy(configPath, configPath + ".bak", true);
            preset.Save(configPath);
            Console.WriteLine("Wrote the " + name + " mapping to " + configPath);
            return ExitCode.Ok;
        }
    }
}
