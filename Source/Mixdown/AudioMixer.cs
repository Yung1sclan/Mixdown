using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;

// COM methods are in native vtable order. Uncalled slots preserve that order.
internal sealed class AudioMixer : IDisposable
{
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevices
    {
        void EnumAudioEndpoints(int flow, uint state, out ICollection devices);
        void GetDefaultAudioEndpoint(int flow, int role, out IDevice device);
    }
    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ICollection
    {
        void Count(out int count);
        void Item(int index, out IDevice device);
    }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevice
    {
        void Activate(ref Guid iid, int context, IntPtr options, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
        void OpenPropertyStore(int mode, out IStore store);
        void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Key { public Guid Format; public int Id; }
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    struct Value { [FieldOffset(0)] public ushort Type; [FieldOffset(8)] public IntPtr Data; }
    [DllImport("ole32.dll")] static extern int PropVariantClear(ref Value value);
    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IStore
    {
        void Count(); void GetAt(); void GetValue(ref Key key, out Value value);
    }
    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IEndpoint
    {
        void Register(); void Unregister(); void Channels(); void SetDb();
        void SetLevel(float level, IntPtr context);
        void GetDb();
        void GetLevel(out float level);
        void SetChannel(); void SetScalar(); void GetChannel(); void GetScalar();
        void Mute(int mute, IntPtr context);
        void GetMute(out int mute);
    }
    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IManager
    {
        void GetControl(); void GetSimple(); void Enumerate(out ISessions sessions);
    }
    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISessions
    {
        void Count(out int count);
        void Get(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
    }
    [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISession
    {
        void GetState(out int state);
        void GetName(); void SetName(); void GetIcon(); void SetIcon(); void GetGroup(); void SetGroup();
        void Register(); void Unregister(); void GetIdentifier(); void GetInstance();
        void GetProcessId(out uint id);
    }
    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IVolume
    {
        void SetLevel(float level, IntPtr context);
        void GetLevel(out float level);
        void Mute(int mute, IntPtr context);
        void GetMute(out int mute);
    }
    public record Output(string Id, string Name, bool Default);
    public record Level(float Volume, bool Muted);
    public record Channel(string Name, Level Current, Action<float> SetVolume, Action<bool> SetMute)
    {
        public void Apply(Level saved)
        {
            if (saved.Muted) SetMute(true);
            SetVolume(Math.Clamp(saved.Volume, 0, 1));
            if (!saved.Muted) SetMute(false);
        }
    }
    readonly List<object> handles = new();
    T Track<T>(T value) { handles.Add(value); return value; }
    T Activate<T>(IDevice device)
    {
        Guid id = typeof(T).GUID;
        device.Activate(ref id, 23, IntPtr.Zero, out object instance);
        return (T)Track(instance);
    }
    public void Dispose()
    {
        for (int i = handles.Count - 1; i >= 0; --i) Marshal.ReleaseComObject(handles[i]);
        handles.Clear();
    }
    public readonly List<Output> Outputs = new();
    public Output Selected { get; private set; }
    public readonly List<Channel> Channels = new();
    public void Read(string preferred = null)
    {
        var devices = Track((IDevices)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"))));
        devices.EnumAudioEndpoints(0, 1, out var collection);
        Track(collection).Count(out var count);
        if (count == 0) return;
        string defaultId = null;
        try { devices.GetDefaultAudioEndpoint(0, 1, out var d); Track(d).GetId(out defaultId); } catch (COMException) { }
        var byId = new Dictionary<string, IDevice>();
        for (int index = 0; index < count; ++index)
        {
            collection.Item(index, out var device);
            Track(device).GetId(out var id);
            byId.Add(id, device);
            device.OpenPropertyStore(0, out var store);
            var key = new Key { Format = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Id = 14 };
            Track(store).GetValue(ref key, out var value);
            try
            {
                string name = value.Type == 31 ? Marshal.PtrToStringUni(value.Data) : null;
                Outputs.Add(new Output(id, name ?? $"Output {index + 1}", id == defaultId));
            }
            finally { PropVariantClear(ref value); }
        }
        Selected = Outputs.FirstOrDefault(o => o.Id == preferred) ?? Outputs.FirstOrDefault(o => o.Default) ?? Outputs.First();
        var output = byId[Selected.Id];
        var master = Activate<IEndpoint>(output);
        master.GetLevel(out float volume);
        master.GetMute(out int mute);
        Channels.Add(new Channel("Master", new Level(volume, mute != 0),
            v => master.SetLevel(v, IntPtr.Zero), m => master.Mute(m ? 1 : 0, IntPtr.Zero)));

        Activate<IManager>(output).Enumerate(out var sessions);
        Track(sessions).Count(out var total);
        var apps = new Dictionary<string, List<(IVolume control, float level, bool muted)>>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < total; ++i)
        {
            try
            {
                sessions.Get(i, out var instance);
                var session = (ISession)Track(instance);
                session.GetState(out int state);
                if (state == 2) continue;
                session.GetProcessId(out uint pid);
                var name = "System sounds";
                if (pid != 0)
                {
                    using var process = Process.GetProcessById((int)pid);
                    name = process.ProcessName;
                }
                var channel = (IVolume)instance;
                channel.GetLevel(out float level);
                channel.GetMute(out int muted);
                if (!apps.TryGetValue(name, out var group)) apps.Add(name, group = new());
                group.Add((channel, level, muted != 0));
            }
            catch (Exception e) when (e is COMException or ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { /* Session ended during enumeration. */ }
        }
        foreach (var (name, group) in apps.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase))
        {
            Channels.Add(new Channel(name, new Level(group.Max(s => s.level), group.All(s => s.muted)),
                v => group.ForEach(s => s.control.SetLevel(v, IntPtr.Zero)),
                m => group.ForEach(s => s.control.Mute(m ? 1 : 0, IntPtr.Zero))));
        }
    }
}
