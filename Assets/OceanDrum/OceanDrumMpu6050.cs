using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;
using UnityEngine;

internal sealed class OceanDrumMpu6050 : IDisposable
{
    private static readonly Regex Acceleration = new Regex(
        @"^Acceleration X:\s*([+-]?\d+(?:\.\d+)?),\s*Y:\s*([+-]?\d+(?:\.\d+)?),\s*Z:\s*([+-]?\d+(?:\.\d+)?)\s*m/s\^2$");
    private readonly byte[] bytes = new byte[512];
    private readonly StringBuilder line = new StringBuilder(96);
    private readonly char[] portNames = new char[32768];
    private SafeFileHandle handle;
    private string selectedPort;
    private string explicitPort;
    private float nextAttempt;
    private bool discardLine;
    private Vector3 gravity;
    private Vector3 neutral;
    private bool calibrated;
    private Vector3 leftAxis;
    private float lastSample = float.NegativeInfinity;

    internal string Status { get; private set; } = "Searching for COM port";
    internal bool HasSignal => Time.unscaledTime - lastSample <= 1.5f;
    internal float AngleDegrees => Vector3.Angle(neutral, gravity);
    internal float Tilt01 => Mathf.InverseLerp(2f, 60f, AngleDegrees);
    internal float SampleTime => lastSample;
    internal bool HasLeftAxis => leftAxis.sqrMagnitude > .5f;
    internal float SignedTilt01
    {
        get
        {
            if (!HasSignal || !HasLeftAxis) return 0f;
            float degrees = Mathf.Atan2(Vector3.Dot(gravity, leftAxis), Vector3.Dot(gravity, neutral)) * Mathf.Rad2Deg;
            return -Mathf.Sign(degrees) * Mathf.InverseLerp(2f, 60f, Mathf.Abs(degrees));
        }
    }

    internal void Update()
    {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        if (handle == null && Time.unscaledTime >= nextAttempt)
        {
            nextAttempt = Time.unscaledTime + 2f;
            TryConnect();
        }
        if (handle == null) return;

        for (int batch = 0; batch < 4; batch++)
        {
            if (!ReadFile(handle, bytes, bytes.Length, out int count, IntPtr.Zero))
            {
                Close();
                Status = $"{selectedPort}: disconnected";
                return;
            }
            if (count == 0) break;
            for (int i = 0; i < count; i++) Consume((char)bytes[i]);
        }
        Status = $"{selectedPort}: {(HasSignal ? "live" : "waiting for acceleration")}";
#else
        Status = "USB sensor requires Windows";
#endif
    }

    internal void NextPort()
    {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        string[] ports = FindPorts();
        int next = Array.IndexOf(ports, selectedPort) + 1;
        Close();
        explicitPort = null;
        selectedPort = ports.Length > 0 ? ports[next % ports.Length] : null;
        calibrated = false;
        leftAxis = Vector3.zero;
        nextAttempt = 0f;
#endif
    }

    internal bool SelectPort(string value)
    {
        string port = value.Trim().ToUpperInvariant();
        if (!IsComPort(port)) return false;
        Close();
        explicitPort = selectedPort = port;
        calibrated = false;
        leftAxis = Vector3.zero;
        nextAttempt = 0f;
        return true;
    }

    private static bool IsComPort(string name) => name.StartsWith("COM", StringComparison.OrdinalIgnoreCase) &&
        int.TryParse(name.Substring(3), NumberStyles.None, CultureInfo.InvariantCulture, out int number) && number > 0;

    internal void Calibrate()
    {
        if (!HasSignal) return;
        neutral = gravity;
        leftAxis = Vector3.zero;
    }

    internal void CalibrateLeft()
    {
        if (HasSignal && AngleDegrees >= 8f && AngleDegrees <= 80f)
            leftAxis = Vector3.ProjectOnPlane(gravity, neutral).normalized;
    }

    private void Consume(char value)
    {
        if (value == '\r') return;
        if (value == '\n')
        {
            if (!discardLine && TryParseAcceleration(line.ToString(), out Vector3 sample))
            {
                gravity = HasSignal ? Vector3.Lerp(gravity, sample.normalized, .65f).normalized : sample.normalized;
                lastSample = Time.unscaledTime;
                if (!calibrated)
                {
                    neutral = gravity;
                    calibrated = true;
                }
            }
            line.Clear();
            discardLine = false;
        }
        else if (line.Length < 160 && !discardLine) line.Append(value);
        else discardLine = true;
    }

    internal static bool TryParseAcceleration(string input, out Vector3 sample)
    {
        sample = default;
        var match = Acceleration.Match(input);
        if (!match.Success || !ParseAxis(match.Groups[1].Value, out float x) ||
            !ParseAxis(match.Groups[2].Value, out float y) || !ParseAxis(match.Groups[3].Value, out float z)) return false;
        sample = new Vector3(x, y, z);
        return sample.sqrMagnitude >= 25f && sample.sqrMagnitude <= 225f;
    }

    private static bool ParseAxis(string value, out float result) =>
        float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out result);

    private void Close()
    {
        handle?.Dispose();
        handle = null;
        lastSample = float.NegativeInfinity;
        line.Clear();
        discardLine = false;
    }

    public void Dispose() => Close();

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    private string[] FindPorts()
    {
        int length = QueryDosDevice(null, portNames, portNames.Length);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (length > 0)
            foreach (string name in new string(portNames, 0, length).Split('\0'))
                if (IsComPort(name)) names.Add(name);

        ReadRegisteredPorts(names);
        var ports = new string[names.Count];
        names.CopyTo(ports);
        Array.Sort(ports, (a, b) => int.Parse(a.Substring(3)).CompareTo(int.Parse(b.Substring(3))));
        return ports;
    }

    private static void ReadRegisteredPorts(HashSet<string> names)
    {
        var localMachine = new IntPtr(unchecked((int)0x80000002));
        if (RegOpenKeyEx(localMachine, @"HARDWARE\DEVICEMAP\SERIALCOMM", 0, 1, out IntPtr key) != 0) return;
        try
        {
            var name = new StringBuilder(256);
            var value = new byte[64];
            for (uint index = 0; ; index++)
            {
                uint nameLength = (uint)name.Capacity;
                uint valueLength = (uint)value.Length;
                int result = RegEnumValue(key, index, name, ref nameLength, IntPtr.Zero, out uint type, value, ref valueLength);
                if (result == 234) continue; // A value does not fit the COM-name buffers.
                if (result != 0) break;
                if (type != 1) continue;
                string port = Encoding.Unicode.GetString(value, 0, (int)valueLength).TrimEnd('\0');
                if (IsComPort(port)) names.Add(port);
            }
        }
        finally { RegCloseKey(key); }
    }

    private void TryConnect()
    {
        if (explicitPort == null)
        {
            string[] ports = FindPorts();
            if (Array.IndexOf(ports, selectedPort) < 0)
            {
                calibrated = false;
                selectedPort = ports.Length == 1 ? ports[0] : null;
            }
            if (selectedPort == null)
            {
                Status = ports.Length > 1 ? "Select the Arduino COM port" : "No COM port detected";
                return;
            }
        }

        var port = CreateFile(@"\\.\" + selectedPort, 0xC0000000, 0, IntPtr.Zero, 3, 0, IntPtr.Zero);
        var dcb = new Dcb { Length = Marshal.SizeOf<Dcb>() };
        var timeouts = new CommTimeouts { ReadInterval = uint.MaxValue };
        if (!port.IsInvalid && GetCommState(port, ref dcb))
        {
            dcb.BaudRate = 115200;
            dcb.Flags = 0x11; // Binary mode and DTR enabled for boards waiting on Serial.
            dcb.ByteSize = 8;
            dcb.Parity = 0;
            dcb.StopBits = 0;
            if (SetCommState(port, ref dcb) && SetCommTimeouts(port, ref timeouts))
            {
                handle = port;
                return;
            }
        }
        int error = Marshal.GetLastWin32Error();
        port.Dispose();
        Status = error == 5 || error == 32 ? $"{selectedPort}: busy (close Serial Monitor)"
            : $"{selectedPort}: cannot open (Windows error {error})";
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Dcb
    {
        internal int Length;
        internal uint BaudRate, Flags;
        internal ushort Reserved, XonLimit, XoffLimit;
        internal byte ByteSize, Parity, StopBits, Xon, Xoff, Error, Eof, Event;
        internal ushort Reserved1;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CommTimeouts
    {
        internal uint ReadInterval, ReadMultiplier, ReadConstant, WriteMultiplier, WriteConstant;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int QueryDosDevice(string name, [Out] char[] target, int length);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security,
        uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetCommState(SafeFileHandle file, ref Dcb dcb);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetCommState(SafeFileHandle file, ref Dcb dcb);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetCommTimeouts(SafeFileHandle file, ref CommTimeouts timeouts);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ReadFile(SafeFileHandle file, [Out] byte[] buffer, int length, out int read, IntPtr overlapped);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegOpenKeyEx(IntPtr root, string subKey, uint options, uint access, out IntPtr key);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegEnumValue(IntPtr key, uint index, StringBuilder name, ref uint nameLength,
        IntPtr reserved, out uint type, [Out] byte[] value, ref uint valueLength);
    [DllImport("advapi32.dll")]
    private static extern int RegCloseKey(IntPtr key);
#endif
}
