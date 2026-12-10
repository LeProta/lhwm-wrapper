using System;
using System.Collections.Generic;
using System.Threading;
using LibreHardwareMonitor.Hardware;

namespace LhwmWrapperTests
{
    // In-memory stand-ins for LibreHardwareMonitor objects: nothing here touches a driver or a device.
    internal sealed class FakeHardware : IHardware
    {
        private readonly List<ISensor> sensors = new List<ISensor>();
        private readonly List<IHardware> subHardware = new List<IHardware>();

        public FakeHardware(string name, params string[] id)
        {
            Name = name;
            Identifier = new Identifier(id);
        }

        public int UpdateCalls;                 // Interlocked: read from several threads
        public int UpdateDelayMs;
        public Exception UpdateThrows;

        public FakeSensor AddSensor(string name, SensorType type, int index, float? value)
        {
            var s = new FakeSensor(this, name, type, index, value);
            sensors.Add(s);
            return s;
        }

        public FakeHardware AddSub(string name, params string[] id)
        {
            var h = new FakeHardware(name, id) { Parent = this };
            subHardware.Add(h);
            return h;
        }

        public void Update()
        {
            Interlocked.Increment(ref UpdateCalls);
            if (UpdateDelayMs > 0) Thread.Sleep(UpdateDelayMs);
            if (UpdateThrows != null) throw UpdateThrows;
        }

        public string GetReport() => "";
        public HardwareType HardwareType { get; set; } = HardwareType.SuperIO;
        public Identifier Identifier { get; set; }
        public string Name { get; set; }
        public IHardware Parent { get; set; }
        public ISensor[] Sensors => sensors.ToArray();
        public IHardware[] SubHardware => subHardware.ToArray();
        public IDictionary<string, string> Properties { get; } = new Dictionary<string, string>();
#pragma warning disable 67
        public event SensorEventHandler SensorAdded;
        public event SensorEventHandler SensorRemoved;
#pragma warning restore 67
        public void Accept(IVisitor visitor) => visitor.VisitHardware(this);
        public void Traverse(IVisitor visitor) { }
    }

    internal sealed class FakeSensor : ISensor
    {
        public FakeSensor(IHardware hardware, string name, SensorType type, int index, float? value)
        {
            Hardware = hardware;
            Name = name;
            SensorType = type;
            Index = index;
            Value = value;
            Identifier = new Identifier(hardware.Identifier, type.ToString().ToLowerInvariant(), index.ToString());
        }

        public IControl Control { get; set; }
        public IHardware Hardware { get; }
        public Identifier Identifier { get; }
        public int Index { get; }
        public bool IsDefaultHidden { get; set; }
        public float? Max { get; set; }
        public float? Min { get; set; }
        public string Name { get; set; }
        public IReadOnlyList<IParameter> Parameters { get; } = new IParameter[0];
        public SensorType SensorType { get; }
        public float? Value { get; set; }
        public IEnumerable<SensorValue> Values { get; } = new SensorValue[0];
        public TimeSpan ValuesTimeWindow { get; set; }
        public void ResetMin() { }
        public void ResetMax() { }
        public void ClearValues() { }
        public void Accept(IVisitor visitor) => visitor.VisitSensor(this);
        public void Traverse(IVisitor visitor) { }
    }

    internal sealed class FakeControl : IControl
    {
        public FakeControl(ISensor sensor)
        {
            Sensor = sensor;
            Identifier = sensor.Identifier;
        }

        public readonly List<float?> Calls = new List<float?>();   // value = SetSoftware, null = SetDefault
        public Exception Throws;

        public void SetDefault()
        {
            if (Throws != null) throw Throws;
            Calls.Add(null);
            ControlMode = ControlMode.Default;
        }

        public void SetSoftware(float value)
        {
            if (Throws != null) throw Throws;
            Calls.Add(value);
            ControlMode = ControlMode.Software;
            SoftwareValue = value;
        }

        public ControlMode ControlMode { get; private set; } = ControlMode.Default;
        public Identifier Identifier { get; }
        public float MaxSoftwareValue => 100;
        public float MinSoftwareValue => 0;
        public ISensor Sensor { get; }
        public float SoftwareValue { get; private set; }
    }
}
