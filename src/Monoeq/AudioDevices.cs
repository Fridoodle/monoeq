// Ported from MonoClip, Capture/AudioDevices.cs (GPL-2.0-or-later).
using System.Runtime.InteropServices;
namespace Monoeq;

// Windows' audio devices (Core Audio) and the live level of a microphone. Ids are the "{...}" part that the engine
// and the registry use; Core Audio puts the direction in front of it.
internal static unsafe class AudioDevices
{
    const uint AllContexts = 23, Active = 1; const int Render = 0, Capture = 1, Console = 0, Communications = 2;
    static readonly Guid EnumeratorClass = new("BCDE0395-E52F-467C-8E3D-C4579291692E"), EnumeratorId = new("A95664D2-9614-4F35-A746-DE8DB63617E6"),
        MeterId = new("C02216F6-8C67-4B5B-9D00-D008E73E0064"), ClientId = new("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), CaptureId = new("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), RenderId = new("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), FriendlyName = new("A45C254E-DF1C-4EFD-8020-67D146A850E0");
    [StructLayout(LayoutKind.Sequential)] struct PropertyKey { public Guid Format; public uint Id; }
    [DllImport("ole32.dll")] static extern int CoCreateInstance(in Guid clsid, IntPtr outer, uint context, in Guid iid, out IntPtr result);
    [DllImport("ole32.dll")] static extern void CoTaskMemFree(IntPtr memory);
    [DllImport("ole32.dll")] static extern int PropVariantClear(byte* value);
    static void** V(IntPtr com) => *(void***)com;
    static void Release(IntPtr com) { if (com != IntPtr.Zero) ((delegate* unmanaged[Stdcall]<IntPtr, uint>)V(com)[2])(com); }
    static IntPtr Enumerator() => CoCreateInstance(EnumeratorClass, IntPtr.Zero, AllContexts, EnumeratorId, out var e) >= 0 ? e : IntPtr.Zero;

    static string Prefix(Kind kind) => kind == Kind.Mic ? "{0.0.1.00000000}." : "{0.0.0.00000000}.";

    // Connected devices, by name.
    public static List<(string Id, string Name)> List(Kind kind)
    {
        var result = new List<(string Id, string Name)>();
        IntPtr enumerator = Enumerator(), collection = IntPtr.Zero; if (enumerator == IntPtr.Zero) return result;
        try
        {
            if (((delegate* unmanaged[Stdcall]<IntPtr, int, uint, IntPtr*, int>)V(enumerator)[3])(enumerator, kind == Kind.Mic ? Capture : Render, Active, &collection) < 0) return result;
            uint count; if (((delegate* unmanaged[Stdcall]<IntPtr, uint*, int>)V(collection)[3])(collection, &count) < 0) return result;
            for (uint i = 0; i < count; i++)
            {
                IntPtr device;
                if (((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)V(collection)[4])(collection, i, &device) < 0) continue;
                try { if (Id(device, kind) is { } id) result.Add((id, Name(device) ?? id)); } finally { Release(device); }
            }
        }
        finally { Release(collection); Release(enumerator); }
        return result.OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
    // The communications microphone, because that is what voice apps use, and the normal output.
    public static string? Default(Kind kind)
    {
        IntPtr enumerator = Enumerator(), device = IntPtr.Zero; if (enumerator == IntPtr.Zero) return null;
        try
        {
            bool mic = kind == Kind.Mic;
            return ((delegate* unmanaged[Stdcall]<IntPtr, int, int, IntPtr*, int>)V(enumerator)[4])(enumerator, mic ? Capture : Render, mic ? Communications : Console, &device) >= 0 ? Id(device, kind) : null;
        }
        finally { Release(device); Release(enumerator); }
    }
    static string? Id(IntPtr device, Kind kind)
    {
        IntPtr text; if (((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)V(device)[5])(device, &text) < 0) return null;
        try { return Marshal.PtrToStringUni(text) is { } id && id.StartsWith(Prefix(kind), StringComparison.Ordinal) ? id[Prefix(kind).Length..] : null; }
        finally { CoTaskMemFree(text); }
    }
    static string? Name(IntPtr device)
    {
        IntPtr store; if (((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)V(device)[4])(device, 0, &store) < 0) return null;
        try
        {
            var key = new PropertyKey { Format = FriendlyName, Id = 14 }; var value = stackalloc byte[32]; // PROPVARIANT; VT_LPWSTR = 31
            if (((delegate* unmanaged[Stdcall]<IntPtr, PropertyKey*, byte*, int>)V(store)[5])(store, &key, value) < 0) return null;
            try { return *(ushort*)value == 31 ? Marshal.PtrToStringUni(*(IntPtr*)(value + 8)) : null; } finally { PropVariantClear(value); }
        }
        finally { Release(store); }
    }
    static IntPtr Activate(IntPtr device, Guid iid)
    {
        IntPtr result; return ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, uint, IntPtr, IntPtr*, int>)V(device)[3])(device, &iid, AllContexts, IntPtr.Zero, &result) >= 0 ? result : IntPtr.Zero;
    }

    static IntPtr OpenClient(string id, Kind kind)
    {
        IntPtr enumerator = Enumerator(), device = IntPtr.Zero; if (enumerator == IntPtr.Zero) return IntPtr.Zero;
        try
        {
            fixed (char* text = Prefix(kind) + id)
                return ((delegate* unmanaged[Stdcall]<IntPtr, char*, IntPtr*, int>)V(enumerator)[5])(enumerator, text, &device) < 0 ? IntPtr.Zero : Activate(device, ClientId);
        }
        finally { Release(device); Release(enumerator); }
    }

    // Plays the microphone, as apps hear it, on the headset until it is disposed.
    public sealed class Listener : IDisposable
    {
        readonly Thread thread;
        volatile bool stop;
        volatile bool playing;
        /// <summary>False when a device could not be opened, or went away.</summary>
        public bool Playing => playing;

        public Listener(string mic, string headset)
        {
            using var opened = new ManualResetEventSlim();
            thread = new Thread(() => { try { Run(mic, headset, () => { playing = true; opened.Set(); }); } finally { playing = false; try { opened.Set(); } catch (ObjectDisposedException) { } } }) { IsBackground = true, Priority = ThreadPriority.Highest };
            thread.Start();
            opened.Wait(3000);
        }

        void Run(string mic, string headset, Action started)
        {
            const uint Convert = 0x88000000; // Windows converts the microphone's format to the one of the headset
            IntPtr input = IntPtr.Zero, output = IntPtr.Zero, capture = IntPtr.Zero, render = IntPtr.Zero, format = IntPtr.Zero;
            try
            {
                if ((input = OpenClient(mic, Kind.Mic)) == IntPtr.Zero || (output = OpenClient(headset, Kind.Headset)) == IntPtr.Zero) return;
                if (((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)V(input)[8])(input, &format) < 0) return;
                // WAVEFORMATEX: samples per second at 4, bytes per frame at 12
                uint rate = *(uint*)(format + 4); int frame = *(ushort*)(format + 12);
                // Shared mode, 200 ms buffers
                if (((delegate* unmanaged[Stdcall]<IntPtr, int, uint, long, long, IntPtr, Guid*, int>)V(input)[3])(input, 0, 0, 2_000_000, 0, format, null) < 0
                    || ((delegate* unmanaged[Stdcall]<IntPtr, int, uint, long, long, IntPtr, Guid*, int>)V(output)[3])(output, 0, Convert, 2_000_000, 0, format, null) < 0) return;
                Guid captureId = CaptureId, renderId = RenderId;
                if (((delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)V(input)[14])(input, &captureId, &capture) < 0
                    || ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)V(output)[14])(output, &renderId, &render) < 0) return;
                Silence(render, rate / 50); // 20 ms in hand, so that it never runs dry
                if (((delegate* unmanaged[Stdcall]<IntPtr, int>)V(output)[10])(output) < 0 || ((delegate* unmanaged[Stdcall]<IntPtr, int>)V(input)[10])(input) < 0) return;
                started();
                while (!stop)
                {
                    IntPtr data, target; uint count, flags, waiting;
                    int result;
                    while ((result = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, uint*, uint*, long*, long*, int>)V(capture)[3])(capture, &data, &count, &flags, null, null)) >= 0 && count > 0)
                    {
                        if (((delegate* unmanaged[Stdcall]<IntPtr, uint*, int>)V(output)[6])(output, &waiting) < 0) return;
                        if (waiting == 0) Silence(render, rate / 50);
                        // The clocks of both devices differ, so a growing delay is cut back by leaving sound out.
                        if (waiting < rate / 12)
                        {
                            const uint Silent = 2;
                            if ((flags & Silent) != 0) Silence(render, count);
                            else if (((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)V(render)[3])(render, count, &target) >= 0)
                            {
                                Buffer.MemoryCopy((void*)data, (void*)target, count * frame, count * frame);
                                ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, int>)V(render)[4])(render, count, 0);
                            }
                        }
                        ((delegate* unmanaged[Stdcall]<IntPtr, uint, int>)V(capture)[4])(capture, count);
                    }
                    if (result < 0) return; // a device was unplugged
                    Thread.Sleep(3);
                }
            }
            finally
            {
                if (input != IntPtr.Zero) ((delegate* unmanaged[Stdcall]<IntPtr, int>)V(input)[11])(input);
                if (output != IntPtr.Zero) ((delegate* unmanaged[Stdcall]<IntPtr, int>)V(output)[11])(output);
                Release(capture); Release(render); Release(input); Release(output);
                if (format != IntPtr.Zero) CoTaskMemFree(format);
            }
        }

        static void Silence(IntPtr render, uint count)
        {
            IntPtr data;
            if (((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)V(render)[3])(render, count, &data) >= 0)
                ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, int>)V(render)[4])(render, count, 2);
        }

        public void Dispose() { stop = true; thread.Join(1000); }
    }

    // The live peak (0 to 1) of a microphone; 0 when it cannot be read. A microphone only reports a level while something
    // records it, so with record the meter keeps a shared stream of its own open (its data is never read).
    public sealed class Meter : IDisposable
    {
        IntPtr meter, client;
        public Meter(string id, bool record)
        {
            IntPtr enumerator = Enumerator(), device = IntPtr.Zero; if (enumerator == IntPtr.Zero) return;
            try
            {
                fixed (char* text = Prefix(Kind.Mic) + id)
                    if (((delegate* unmanaged[Stdcall]<IntPtr, char*, IntPtr*, int>)V(enumerator)[5])(enumerator, text, &device) < 0) return;
                meter = Activate(device, MeterId);
                if (!record || (client = Activate(device, ClientId)) == IntPtr.Zero) return;
                IntPtr format; if (((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)V(client)[8])(client, &format) < 0) return;
                try
                {
                    // Shared mode, 200 ms buffer; then Start.
                    if (((delegate* unmanaged[Stdcall]<IntPtr, int, uint, long, long, IntPtr, Guid*, int>)V(client)[3])(client, 0, 0, 2_000_000, 0, format, null) >= 0)
                        ((delegate* unmanaged[Stdcall]<IntPtr, int>)V(client)[10])(client);
                }
                finally { CoTaskMemFree(format); }
            }
            finally { Release(device); Release(enumerator); }
        }
        public float Peak
        {
            get { float peak; return meter != IntPtr.Zero && ((delegate* unmanaged[Stdcall]<IntPtr, float*, int>)V(meter)[3])(meter, &peak) >= 0 ? Math.Clamp(peak, 0, 1) : 0; }
        }
        public void Dispose()
        {
            if (client != IntPtr.Zero) { ((delegate* unmanaged[Stdcall]<IntPtr, int>)V(client)[11])(client); Release(client); client = IntPtr.Zero; }
            Release(meter); meter = IntPtr.Zero;
        }
    }
}
