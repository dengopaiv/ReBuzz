using Buzz.MachineInterface;
using ReBuzzTests.Automation;
using ReBuzzTests.Automation.TestMachines;
using ReBuzzTests.Automation.TestMachinesControllers;

namespace ReBuzzTests
{
    /// <summary>
    /// Old Buzz machines are 32-bit DLLs, which ReBuzz (64-bit) runs in bin32\ReBuzzEngine32.exe.
    /// These tests use real ones from RunTime/Gear.
    /// </summary>
    public class Native32BitMachineTests
    {
        private const string HostProcess = "ReBuzzEngine32";
        private const int NoteA4 = (4 << 4) | 10;

        [TestCase("Jeskola Bass 3")]
        [TestCase("Jeskola Organ")]
        [TestCase("Jeskola Bass")]
        public void GeneratorPlaysANoteThroughMaster(string machineName)
        {
            using var driver = new Driver();
            var generator = new DynamicMachineController(machineName, "gen");
            driver.Gear.AddShippedMachine(new ShippedNativeMachineInfo(machineName, isEffect: false));
            driver.Start();

            driver.MachineGraph.InsertMachineInstanceConnectedToMasterFor(generator);
            driver.AssertMachineRunsIn(generator, HostProcess);
            driver.PlayNote(generator, NoteA4);
            var samples = driver.ReadStereoSamples(20000);

            samples.AssertIsAudible();
            driver.AssertMachineRunsIn(generator, HostProcess);
        }

        [TestCase("Jeskola Distortion")]
        [TestCase("Jeskola Wave Shaper")]
        public void EffectPassesSoundOn(string machineName)
        {
            using var driver = new Driver();
            var synth = SynthController.NewInstance();
            var effect = new DynamicMachineController(machineName, "fx");
            driver.Gear.AddDynamicGenerator(SynthController.Info);
            driver.Gear.AddShippedMachine(new ShippedNativeMachineInfo(machineName, isEffect: true));
            driver.Start();

            driver.MachineGraph.InsertMachineInstanceConnectedToMasterFor(effect);
            driver.MachineGraph.InsertMachineInstanceFor(synth);
            driver.MachineGraph.Connect(synth, effect);
            driver.MachineGraph.ExecuteMachineCommand(synth.SetStereoSampleValueTo(new Sample(1000, 1000)));
            var samples = driver.ReadStereoSamples(2000);

            samples.AssertIsAudible();
            driver.AssertMachineRunsIn(effect, HostProcess);
        }
    }
}
