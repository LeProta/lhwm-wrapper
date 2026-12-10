using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;

namespace LHWMWrapperNameSpace
{
    // Behaviour is driven by environment variables, which the native test sets before each call:
    //   LHWM_FAKE_THROW=1        every call throws InvalidOperationException
    //   LHWM_FAKE_MAP_SIZE=n     GetHardwareSensorMap returns n sensors spread over 6 hardware
    //   LHWM_FAKE_EXIT_MARKER=f  the first instance writes f from an AppDomain.ProcessExit handler
    // Special identifiers: "__instance" returns this object's hash, "__constructions" the number
    // of LHWMWrapper objects built in the process.
    public class LHWMWrapper
    {
        private static readonly object sync = new object();
        private static LHWMWrapper instance;
        private static int constructions;

        public static LHWMWrapper GetInstance()
        {
            lock (sync)
            {
                return instance ?? (instance = new LHWMWrapper());
            }
        }

        private LHWMWrapper()
        {
            Interlocked.Increment(ref constructions);
            string marker = Environment.GetEnvironmentVariable("LHWM_FAKE_EXIT_MARKER");
            if (!string.IsNullOrEmpty(marker))
                AppDomain.CurrentDomain.ProcessExit += (s, e) => File.WriteAllText(marker, "ProcessExit");
        }

        private static void MaybeThrow()
        {
            if (Environment.GetEnvironmentVariable("LHWM_FAKE_THROW") == "1")
                throw new InvalidOperationException("fake: hardware update failed");
        }

        public Dictionary<string, List<Tuple<string, string, string>>> GetHardwareSensorMap()
        {
            MaybeThrow();
            int.TryParse(Environment.GetEnvironmentVariable("LHWM_FAKE_MAP_SIZE"), out int n);
            var map = new Dictionary<string, List<Tuple<string, string, string>>>();
            for (int i = 0; i < n; i++)
            {
                string hw = "Hardware " + (i % 6) + " : /hw/" + (i % 6);
                if (!map.TryGetValue(hw, out var list)) map[hw] = list = new List<Tuple<string, string, string>>();
                list.Add(Tuple.Create("Sensor #" + i, "Temperature", "/hw/" + (i % 6) + "/temperature/" + i));
            }
            return map;
        }

        public float GetSensorValue(string identifier)
        {
            MaybeThrow();
            if (identifier == "__instance") return RuntimeHelpers.GetHashCode(this);
            if (identifier == "__constructions") return Volatile.Read(ref constructions);
            return 42f;
        }

        public void SetControlValue(string identifier, float value) => MaybeThrow();
        public void SetControlDefault(string identifier) => MaybeThrow();
        public string GetReport() { MaybeThrow(); return "fake report"; }
    }
}
