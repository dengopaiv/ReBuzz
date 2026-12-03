using AtmaFileSystem;
using BuzzGUI.Interfaces;
using ReBuzz.Core;
using System.IO;
using System.Runtime.CompilerServices;

namespace ReBuzzTests.Automation.TestMachines
{
    /// <summary>
    /// A 32-bit native machine that ReBuzz ships in RunTime/Gear.
    /// </summary>
    public class ShippedNativeMachineInfo(string name, bool isEffect)
    {
        public string Name => name;
        public bool IsEffect => isEffect;
        public string DllName => name + ".dll";

        public AbsoluteFilePath SourceFile => AbsoluteFilePath.Value(
            Path.Combine(RunTimeGearDir(), isEffect ? "Effects" : "Generators", DllName));

        internal MachineDLL GetMachineDll(ReBuzzCore buzz, AbsoluteFilePath location)
        {
            return new MachineDLL
            {
                Name = name,
                Buzz = buzz,
                Path = location.ToString(),
                Is64Bit = false,
                IsOutOfProcess = true,
                MachineInfo = new MachineInfo
                {
                    Name = name,
                    ShortName = name,
                    Author = "",
                    MinTracks = 1,
                    MaxTracks = 1,
                    Type = isEffect ? MachineType.Effect : MachineType.Generator,
                    Version = 15
                },
                SHA1Hash = "258A3DE5BA33E71D69271E36557EA8E4E582298E"
            };
        }

        private static string RunTimeGearDir([CallerFilePath] string thisFile = "") =>
            Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", "..", "..", "RunTime", "Gear"));
    }
}
