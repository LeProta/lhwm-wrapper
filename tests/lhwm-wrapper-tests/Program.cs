using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using LHWMWrapperNameSpace;
using LibreHardwareMonitor.Hardware;

namespace LhwmWrapperTests
{
    internal static class Program
    {
        private static int failures;

        private static void Check(bool ok, string what)
        {
            if (ok) return;
            failures++;
            Console.WriteLine("    FAIL: " + what);
        }

        private static void Run(string name, Action test)
        {
            int before = failures;
            try { test(); }
            catch (Exception e) { failures++; Console.WriteLine("    FAIL: unexpected " + e.GetType().Name + ": " + e.Message); }
            Console.WriteLine((failures == before ? "PASS " : "FAIL ") + name);
        }

        private static int Main()
        {
            Run("MapListsHardwareAndSubHardwareSensors", MapListsHardwareAndSubHardwareSensors);
            Run("ZeroMeansUnknownIdNullValueOrZero", ZeroMeansUnknownIdNullValueOrZero);
            Run("UpdateAtMostOncePerWindow", UpdateAtMostOncePerWindow);
            Run("FailingUpdatePropagatesAndReleasesLock", FailingUpdatePropagatesAndReleasesLock);
            Run("ControlsReachTheSensorControl", ControlsReachTheSensorControl);
            Run("ControlExceptionPropagates", ControlExceptionPropagates);
            Run("MeasureLockContention", MeasureLockContention);
            Run("MeasureReadCost", MeasureReadCost);
            Console.WriteLine(failures == 0 ? "ALL PASSED" : failures + " FAILURE(S)");
            return failures;
        }

        private static void MapListsHardwareAndSubHardwareSensors()
        {
            var mb = new FakeHardware("Board", "motherboard");
            var sio = mb.AddSub("Nuvoton NCT6799D", "lpc", "nct6799d", "0");
            sio.AddSensor("Fan #1", SensorType.Control, 0, 40);
            var cpu = new FakeHardware("Ryzen", "amdcpu", "0");
            cpu.AddSensor("Core (Tctl/Tdie)", SensorType.Temperature, 2, 55);

            var w = new LHWMWrapper(new IHardware[] { mb, cpu });
            var map = w.GetHardwareSensorMap();

            Check(map.Count == 2, "two hardware keys, got " + map.Count);
            var mbList = map["Board : /motherboard"];
            Check(mbList.Count == 1 && mbList[0].Item1 == "Nuvoton NCT6799D Fan #1"
                  && mbList[0].Item2 == "Control" && mbList[0].Item3 == "/lpc/nct6799d/0/control/0",
                  "sub-hardware sensor entry: " + string.Join(",", mbList));
            var cpuList = map["Ryzen : /amdcpu/0"];
            Check(cpuList.Count == 1 && cpuList[0].Item1 == "Core (Tctl/Tdie)"
                  && cpuList[0].Item3 == "/amdcpu/0/temperature/2", "cpu sensor entry");
            Check(mb.UpdateCalls == 0 && cpu.UpdateCalls == 0, "building the map updates no hardware");
        }

        // GetSensorValue returns 0 for an unknown identifier, a sensor without value and a real 0:
        // a caller cannot tell them apart.
        private static void ZeroMeansUnknownIdNullValueOrZero()
        {
            var cpu = new FakeHardware("Ryzen", "amdcpu", "0");
            cpu.AddSensor("Tctl", SensorType.Temperature, 0, null);
            cpu.AddSensor("Load", SensorType.Load, 1, 0f);
            var w = new LHWMWrapper(new IHardware[] { cpu });

            Check(w.GetSensorValue("/does/not/exist") == 0f, "unknown id reads 0");
            Check(cpu.UpdateCalls == 0, "unknown id updates nothing");
            Check(w.GetSensorValue("/amdcpu/0/temperature/0") == 0f, "null value reads 0");
            Check(w.GetSensorValue("/amdcpu/0/load/1") == 0f, "real 0 reads 0");
        }

        private static void UpdateAtMostOncePerWindow()
        {
            var sio = new FakeHardware("NCT6799D", "lpc", "nct6799d", "0");
            var ids = Enumerable.Range(0, 7)
                .Select(i => sio.AddSensor("Fan #" + i, SensorType.Fan, i, 1000 + i).Identifier.ToString()).ToList();
            var w = new LHWMWrapper(new IHardware[] { sio });

            foreach (var id in ids) { w.GetSensorValue(id); w.GetSensorValue(id); }
            Check(sio.UpdateCalls == 1, "14 reads in one window: 1 update, got " + sio.UpdateCalls);
            Thread.Sleep(300);
            Check(w.GetSensorValue(ids[3]) == 1003f, "value after window");
            Check(sio.UpdateCalls == 2, "next window: 2 updates, got " + sio.UpdateCalls);
        }

        private static void FailingUpdatePropagatesAndReleasesLock()
        {
            var gpu = new FakeHardware("GPU", "gpu-nvidia", "0") { UpdateThrows = new InvalidOperationException("driver gone") };
            var cpu = new FakeHardware("CPU", "amdcpu", "0");
            var g = gpu.AddSensor("GPU Core", SensorType.Temperature, 0, 60).Identifier.ToString();
            var c = cpu.AddSensor("Tctl", SensorType.Temperature, 0, 50).Identifier.ToString();
            var w = new LHWMWrapper(new IHardware[] { gpu, cpu });

            Exception caught = null;
            try { w.GetSensorValue(g); } catch (Exception e) { caught = e; }
            Check(caught is InvalidOperationException, "Update() exception reaches the caller");

            float other = -1;
            var t = new Thread(() => other = w.GetSensorValue(c));
            t.Start();
            Check(t.Join(2000) && other == 50f, "lock released after the exception");

            for (int i = 0; i < 4; i++) { try { w.GetSensorValue(g); } catch (InvalidOperationException) { } }
            Console.WriteLine("    info: 5 reads of a hardware whose Update() throws -> " + gpu.UpdateCalls + " Update() calls");
        }

        private static void ControlsReachTheSensorControl()
        {
            var sio = new FakeHardware("NCT6799D", "lpc", "nct6799d", "0");
            var s = sio.AddSensor("Fan #1", SensorType.Control, 0, 40);
            var ctl = new FakeControl(s);
            s.Control = ctl;
            var noCtl = sio.AddSensor("Fan #2", SensorType.Control, 1, 40);
            var w = new LHWMWrapper(new IHardware[] { sio });

            w.SetControlValue(s.Identifier.ToString(), 65f);
            w.SetControlDefault(s.Identifier.ToString());
            w.SetControlValue(noCtl.Identifier.ToString(), 65f);    // no control: ignored
            w.SetControlValue("/does/not/exist", 65f);              // unknown: ignored
            w.SetControlDefault("/does/not/exist");
            Check(ctl.Calls.SequenceEqual(new float?[] { 65f, null }), "SetSoftware(65) then SetDefault()");
            Check(ctl.ControlMode == ControlMode.Default, "control back to default");
            Check(sio.UpdateCalls == 0, "controls do not update the hardware");
        }

        private static void ControlExceptionPropagates()
        {
            var sio = new FakeHardware("NCT6799D", "lpc", "nct6799d", "0");
            var s = sio.AddSensor("Fan #1", SensorType.Control, 0, 40);
            s.Control = new FakeControl(s) { Throws = new UnauthorizedAccessException("PawnIO") };
            var w = new LHWMWrapper(new IHardware[] { sio });

            Exception caught = null;
            try { w.SetControlValue(s.Identifier.ToString(), 30f); } catch (Exception e) { caught = e; }
            Check(caught is UnauthorizedAccessException, "SetSoftware() exception reaches the caller");
        }

        // Two callers (the LCD and Pump plugins) reading different hardware: the single lock makes the
        // second one wait for the first one's Update().
        private static void MeasureLockContention()
        {
            var slow = new FakeHardware("SuperIO", "lpc", "nct6799d", "0") { UpdateDelayMs = 50 };
            var fast = new FakeHardware("CPU", "amdcpu", "0");
            var a = slow.AddSensor("Fan #1", SensorType.Fan, 0, 900).Identifier.ToString();
            var b = fast.AddSensor("Tctl", SensorType.Temperature, 0, 50).Identifier.ToString();
            var w = new LHWMWrapper(new IHardware[] { slow, fast });

            var t = new Thread(() => w.GetSensorValue(a));
            t.Start();
            while (Volatile.Read(ref slow.UpdateCalls) == 0) Thread.SpinWait(100);   // slow Update() under way
            var sw = Stopwatch.StartNew();
            w.GetSensorValue(b);
            double waited = sw.Elapsed.TotalMilliseconds;
            t.Join();
            Console.WriteLine("    info: read of another hardware during a 50 ms Update() waited " + waited.ToString("F1") + " ms");
            Check(waited > 30, "reads are serialised by the single lock");
        }

        private static void MeasureReadCost()
        {
            var sio = new FakeHardware("NCT6799D", "lpc", "nct6799d", "0");
            var id = sio.AddSensor("Fan #1", SensorType.Fan, 0, 1000).Identifier.ToString();
            var w = new LHWMWrapper(new IHardware[] { sio });
            for (int i = 0; i < 10000; i++) w.GetSensorValue(id);
            const int n = 1000000;
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < n; i++) w.GetSensorValue(id);
            Console.WriteLine("    info: GetSensorValue managed path " + (sw.Elapsed.TotalMilliseconds * 1e6 / n).ToString("F0") + " ns/read (hardware update excluded)");
        }
    }
}
