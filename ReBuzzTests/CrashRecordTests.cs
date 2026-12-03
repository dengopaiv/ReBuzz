using AwesomeAssertions;
using ReBuzz.Diagnostics;
using ReBuzzTests.Automation;
using ReBuzzTests.Automation.TestMachines;
using ReBuzzTests.Automation.TestMachinesControllers;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace ReBuzzTests
{
    /// <summary>
    /// The session log, crash records and the crash-proof machine scan. Uses a log folder of its own.
    /// Crashed engines end themselves without Windows Error Reporting.
    /// </summary>
    [NonParallelizable]
    public class CrashRecordTests
    {
        private string folder;
        private readonly List<string> spoken = new();

        [SetUp]
        public void SetUp()
        {
            folder = Path.Combine(Path.GetTempPath(), "ReBuzzLogTest " + Guid.NewGuid());
            SessionLog.Reset();
            SessionLog.Start(folder, "Test");
            spoken.Clear();
            CrashLog.Spoken += Remember;
        }

        [TearDown]
        public void TearDown()
        {
            CrashLog.Spoken -= Remember;
            SessionLog.Reset();
            try { Directory.Delete(folder, true); } catch (IOException) { }
        }

        private void Remember(string text)
        {
            lock (spoken)
                spoken.Add(text);
        }

        private string[] Records() => Directory.GetFiles(folder, "Crash *.txt").Select(File.ReadAllText).ToArray();

        private string Log()
        {
            using var reader = new StreamReader(new FileStream(SessionLog.FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
            return reader.ReadToEnd();
        }

        private string WaitForRecord(string text)
        {
            string found = null;
            SpinWait.SpinUntil(() => (found = Records().FirstOrDefault(r => r.Contains(text))) != null, 10000);
            TestContext.Out.WriteLine(found);
            found.Should().NotBeNull($"a crash record should contain \"{text}\"; there are: {string.Join("\n----\n", Records())}");
            return found;
        }

        [Test]
        public void MachineThatAbortsIsRecordedWithADumpAndSpoken()
        {
            using var driver = new Driver();
            var machine = FakeNativeGeneratorStereoController.NewInstance("crashingGen");
            driver.Gear.AddPrecompiledGenerator(FakeNativeGeneratorInfo.StereoGeneratorInstance);
            driver.Start();
            driver.Gear.EnableGeneratorCrashingFor(machine, MethodsToCrashOn.Tick);
            driver.MachineGraph.InsertMachineInstanceConnectedToMasterFor(machine);
            driver.ReadStereoSamples(1);

            var record = WaitForRecord("crashingGen crashed");
            record.Should().Contain("the machine called abort()");
            record.Should().Contain("FakeNativeStereoGenerator.dll");
            record.Should().Contain("Engine: 64-bit");
            record.Should().Contain("AudioTick, not answered");
            record.Should().Contain("Where: ");
            record.Should().Contain("Frame 0: ");
            record.Should().Contain("Last log lines:");
            Directory.GetFiles(folder, "Crash *.dmp").Should().ContainSingle();
            Directory.GetFiles(folder, "Engine *").Should().BeEmpty();

            Thread.Sleep(3000);     // time for a second, wrong, report
            Records().Should().ContainSingle();
            spoken.Should().Equal("crashingGen crashed");
            CrashLog.LastCrashText().Should().Be(record);
        }

        [Test]
        public void MachineThatCrashesWhileBeingCreatedIsNamed()
        {
            using var driver = new Driver();
            var machine = FakeNativeGeneratorStereoController.NewInstance("crashingGen");
            driver.Gear.AddPrecompiledGenerator(FakeNativeGeneratorInfo.StereoGeneratorInstance);
            driver.Start();
            driver.Gear.EnableGeneratorCrashingFor(machine, MethodsToCrashOn.Constructor);
            driver.MachineGraph.InsertMachineInstanceConnectedToMasterFor(machine);

            WaitForRecord("crashingGen crashed").Should().Contain("UINewMI, not answered");
            Thread.Sleep(1500);
            spoken.Should().Equal("crashingGen crashed");
        }

        [Test]
        public void DeletingAMachineIsNotACrash()
        {
            using (var driver = new Driver())
            {
                var machine = FakeNativeGeneratorStereoController.NewInstance("gen");
                driver.Gear.AddPrecompiledGenerator(FakeNativeGeneratorInfo.StereoGeneratorInstance);
                driver.Start();
                driver.MachineGraph.InsertMachineInstanceConnectedToMasterFor(machine);
                driver.DeleteMachine(machine);
                Log().Should().Contain("Creating machine gen: FakeNativeStereoGenerator, 64-bit");
                Log().Should().Contain("Created machine gen");
                Log().Should().Contain("Deleting machine gen");
            }

            Thread.Sleep(1500);
            Records().Should().BeEmpty();
            spoken.Should().BeEmpty();
        }

        [Test]
        public void ScanGoesOnAfterDllsThatCrashAbortOrHang()
        {
            using var driver = new Driver();
            driver.Start();
            // Scanned in this order.
            driver.AddGeneratorToScan("A good.x64.dll");
            driver.AddGeneratorToScan("B CrashOnScan.x64.dll");
            driver.AddGeneratorToScan("C good.x64.dll");
            driver.AddGeneratorToScan("D HangOnScan.x64.dll");
            driver.AddGeneratorToScan("E AbortOnScan.x64.dll");
            driver.AddGeneratorToScan("F good.x64.dll");

            var names = driver.ScanMachines(3000).GeneratorMachineDLLs.Select(m => m.Name);

            names.Should().Equal("A good", "C good", "F good");
            Records().Should().HaveCount(3);
            var crash = WaitForRecord("B CrashOnScan.x64.dll could not be scanned: engine crashed, access violation");
            crash.Should().Contain("tried to write address 0x0000000000000000");
            crash.Should().Contain("Where: B CrashOnScan.x64.dll+0x");
            crash.Should().Contain("UILoadLibrary, not answered");
            WaitForRecord("D HangOnScan.x64.dll could not be scanned: no answer in 3 seconds");
            WaitForRecord("E AbortOnScan.x64.dll could not be scanned: engine crashed, the machine called abort()");
            ReBuzz.FileOps.MachineDLLScanner.LastScanProblems.Should()
                .Be("3 machines could not be scanned: B CrashOnScan.x64.dll, D HangOnScan.x64.dll, E AbortOnScan.x64.dll.");
            spoken.Should().BeEmpty();      // the scan speaks one summary instead
        }

        [Test]
        public void BadDllsAreSkippedUntilTheyChangeOrARescanIsAskedFor()
        {
            using var driver = new Driver();
            driver.Start();
            driver.AddGeneratorToScan("B CrashOnScan.x64.dll");
            driver.AddGeneratorToScan("C good.x64.dll");

            driver.ScanMachines(3000);
            Records().Should().HaveCount(1);

            driver.ScanMachines(3000).GeneratorMachineDLLs.Select(m => m.Name).Should().Equal("C good");
            Records().Should().HaveCount(1);
            ReBuzz.FileOps.MachineDLLScanner.LastScanProblems.Should().BeNull();

            driver.ScanMachines(3000, retrySkipped: true);
            Records().Should().HaveCount(2);

            driver.TouchGeneratorToScan("B CrashOnScan.x64.dll");
            driver.ScanMachines(3000);
            Records().Should().HaveCount(3);
        }

        [Test]
        public void DllIsNotBlamedForTheCrashOfAnEarlierOne()
        {
            using var driver = new Driver();
            driver.Start();
            driver.AddGeneratorToScan("A CrashAfterScan.x64.dll");
            driver.AddGeneratorToScan("B SlowScan.x64.dll");

            driver.ScanMachines(5000).GeneratorMachineDLLs.Select(m => m.Name)
                .Should().Equal("A CrashAfterScan", "B SlowScan");
            Records().Should().BeEmpty();
        }

        [Test]
        public void LoadingAMachineDllWithoutItsHelperDllsDoesNotStopTheScan()
        {
            using var driver = new Driver();
            driver.Start();
            driver.AddBrokenDllToScan("A not a machine.x64.dll");
            driver.AddGeneratorToScan("C good.x64.dll");

            driver.ScanMachines(3000).GeneratorMachineDLLs.Select(m => m.Name).Should().Equal("C good");
            Records().Should().BeEmpty();
        }

        [Test]
        public void UnfinishedSessionIsRecordedAtTheNextStart()
        {
            SessionLog.Reset();
            File.WriteAllText(Path.Combine(folder, "ReBuzz 2001-01-01 00.00.00.log"), "00:00:00.000 INF Test, process 999999\r\n00:00:01.000 INF Creating machine Foo\r\n");
            foreach (var f in Directory.GetFiles(folder).Where(f => !f.Contains("2001")))
                File.Delete(f);

            SessionLog.Start(folder, "Test");
            WaitForRecord("ReBuzz ended without closing").Should().Contain("Creating machine Foo");

            SessionLog.Reset();
            SessionLog.Start(folder, "Test");
            Records().Should().ContainSingle();
        }

        [Test]
        public void SessionThatEndedIsNotRecordedAndOldLogsAreRemoved()
        {
            for (int i = 0; i < 15; i++)
            {
                SessionLog.Reset();
                SessionLog.Start(folder, "Test");
            }
            Records().Should().BeEmpty();
            Directory.GetFiles(folder, "ReBuzz *.log").Should().HaveCount(10);
        }

        [Test]
        public void ErrorInReBuzzIsRecordedWithItsStack()
        {
            try
            {
                throw new InvalidOperationException("outer", new ArgumentException("inner"));
            }
            catch (Exception e)
            {
                CrashLog.ReBuzzFailed(e, "Unhandled exception in the user interface");
            }

            var record = WaitForRecord("ReBuzz error: InvalidOperationException: outer");
            record.Should().Contain("System.ArgumentException: inner");
            record.Should().Contain(nameof(ErrorInReBuzzIsRecordedWithItsStack));
        }
    }
}
