using Buzz.MachineInterface;
using ReBuzzTests.Automation;
using ReBuzzTests.Automation.TestMachines;
using ReBuzzTests.Automation.TestMachinesControllers;
using AwesomeAssertions;
using System.IO;
using System.Text;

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

        /// <summary>
        /// A song without saved parameter layouts is not loaded when a machine is missing. The machines before it
        /// exist by then but were never initialised: Stop would let them use memory they have not set up.
        /// </summary>
        [Test]
        public void DoesNotStopMachinesOfASongThatFailedToLoadBeforeInitialisingThem()
        {
            const string loadedMachine = "Jeskola Noise Generator";
            const string missingMachine = "No Such Machine";
            using var driver = new Driver();
            driver.Gear.AddShippedMachine(new ShippedNativeMachineInfo(loadedMachine, isEffect: false));
            driver.Start();
            var song = driver.RandomSongPath(".bmw");
            File.WriteAllBytes(song.ToString(), SongWithoutParameterLayouts(loadedMachine, missingMachine));
            var loadsBefore = driver.ReBuzzLog.CountOf("Load Machine: " + loadedMachine);
            var stopsBefore = driver.ReBuzzLog.CountOf("[Engine32] Stop");

            driver.DawCommands.LoadSong(DialogChoices.Select(song));

            driver.AssertErrorReportedToUser("Error loading " + song,
                "To load this song, you need to have following machine in your Gear forlder: " + missingMachine);
            driver.ReBuzzLog.CountOf("Load Machine: " + loadedMachine).Should().Be(loadsBefore + 1);
            driver.ReBuzzLog.CountOf("[Engine32] Stop").Should().Be(stopsBefore);
        }

        /// <summary>
        /// ReBuzz used to go on believing that a song was loading: changes were not marked as unsaved, so it did not
        /// ask to save them, and some announcements stayed silent.
        /// </summary>
        [TestCase(".bmw")]
        [TestCase(".bmxml")]
        public void TracksChangesAfterASongFailedToLoad(string extension)
        {
            using var driver = new Driver();
            driver.Start();
            var song = driver.RandomSongPath(extension);
            File.WriteAllBytes(song.ToString(), SongWithoutParameterLayouts("No Such Machine"));    // no valid .bmxml either

            driver.DawCommands.LoadSong(DialogChoices.Select(song));

            driver.AssertChangesAreTracked();
        }

        private static byte[] SongWithoutParameterLayouts(params string[] generators)
        {
            var machines = new MemoryStream();
            using (var w = new BinaryWriter(machines, Encoding.Latin1, leaveOpen: true))
            {
                void Text(string text) => w.Write(Encoding.Latin1.GetBytes(text + "\0"));
                w.Write((ushort)(generators.Length + 1));
                Text("Master");
                w.Write((byte)0);                                                   // type
                w.Write(0f); w.Write(0f); w.Write(0); w.Write((ushort)0);           // position, data, attributes
                w.Write((ushort)0); w.Write((ushort)126); w.Write((byte)4);         // volume, BPM, TPB
                w.Write((ushort)0);                                                 // tracks
                foreach (var name in generators)
                {
                    Text(name);
                    w.Write((byte)1);
                    Text(name);
                    w.Write(0f); w.Write(0f); w.Write(0); w.Write((ushort)0);
                    w.Write((ushort)0);                                             // tracks
                }
            }

            var sections = new (string Name, byte[] Data)[] { ("MACH", machines.ToArray()), ("CONN", new byte[2]), ("WAVT", new byte[2]) };
            var song = new MemoryStream();
            using var s = new BinaryWriter(song, Encoding.Latin1);
            s.Write(Encoding.Latin1.GetBytes("Buzz"));
            s.Write(sections.Length);
            var offset = 8 + 12 * sections.Length;
            foreach (var (name, data) in sections)
            {
                s.Write(Encoding.Latin1.GetBytes(name)); s.Write(offset); s.Write(data.Length);
                offset += data.Length;
            }
            foreach (var (_, data) in sections)
                s.Write(data);
            s.Flush();
            return song.ToArray();
        }
    }
}
