using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Droplet;

/// <summary>
/// Load and temperature of the graphics card, asked from Windows in the way the Task Manager does it. Works for every maker, needs no
/// administrator rights, and does without the maker's own library, which takes 20 MB of memory as long as it is loaded.
/// </summary>
public static unsafe class GpuMeter
{
    [StructLayout(LayoutKind.Sequential)] struct Luid { public uint L; public int H; }
    [StructLayout(LayoutKind.Sequential)] struct Info { public uint Handle; public Luid Id; public uint Sources; public int Precise; }
    [StructLayout(LayoutKind.Sequential)] struct List { public uint N; public Info* All; }
    [StructLayout(LayoutKind.Sequential)] struct Query { public uint Handle; public int Type; public void* Data; public uint Size; }
    [DllImport("gdi32.dll")] static extern int D3DKMTEnumAdapters2(List* l);
    [DllImport("gdi32.dll")] static extern int D3DKMTCloseAdapter(uint* h);
    [DllImport("gdi32.dll")] static extern int D3DKMTQueryAdapterInfo(Query* q);
    [DllImport("gdi32.dll")] static extern int D3DKMTQueryStatistics(byte* b);
    const int Memory = 3, Kind = 15, State = 62, Card = 0, Engine = 5, Answer = 24, Which = 800, Room = 2048;   // what to ask for; where the answer and the engine's number are

    static Info card; static (long ran, long at, bool busy)[] engines = []; static int turn;
    public static bool Found { get; private set; }

    /// <summary>Looks for the card with the most memory of its own. In a notebook with two that is the fast one.</summary>
    public static bool Find()
    {
        if (Found) { uint old = card.Handle; D3DKMTCloseAdapter(&old); Found = false; }
        try
        {
            List l = default; if (D3DKMTEnumAdapters2(&l) != 0 || l.N == 0) return false; var all = new Info[l.N + 4]; ulong most = 0;
            fixed (Info* a = all)
            {
                ulong* own = stackalloc ulong[3]; l.N = (uint)all.Length; l.All = a; if (D3DKMTEnumAdapters2(&l) != 0) return false;
                for (int i = 0; i < l.N; i++)
                {
                    uint kind = 0; own[0] = 0; bool good = Ask(a[i].Handle, Kind, &kind, 4) && (kind & 1) != 0 && (kind & 4) == 0 && Ask(a[i].Handle, Memory, own, 24);   // draws, and is not made of software
                    if (good && (!Found || own[0] > most)) { if (Found) { uint h = card.Handle; D3DKMTCloseAdapter(&h); } card = a[i]; most = own[0]; Found = true; } else { uint h = a[i].Handle; D3DKMTCloseAdapter(&h); }
                }
            }
            byte* b = stackalloc byte[Room]; int n = Found && Statistics(Card, 0, b) ? *(int*)(b + Answer + 4) : 0; if (n is < 1 or > 64) { if (Found) { uint h = card.Handle; D3DKMTCloseAdapter(&h); } return Found = false; }
            engines = new (long, long, bool)[n]; Read(out _, out _); return Found;
        }
        catch (EntryPointNotFoundException) { return Found = false; }
    }
    /// <param name="load">How busy the busiest part of the card was since the last time, in percent.</param>
    public static bool Read(out double load, out double? heat)
    {
        load = 0; heat = null; if (!Found) return false; byte* b = stackalloc byte[Room]; bool known = false; turn++;
        for (int i = 0; i < engines.Length; i++)
        {
            // Asking for one engine takes almost half a millisecond, and a card has more than a dozen. Those at rest take turns; the first one draws.
            ref var e = ref engines[i]; if (i > 0 && e.at != 0 && !e.busy && (turn + i) % 4 != 0) continue;
            if (!Statistics(Engine, i, b)) return false; long t = *(long*)(b + Answer), now = Stopwatch.GetTimestamp(); double use = e.at == 0 ? 0 : (t - e.ran) / ((now - e.at) * 1e7 / Stopwatch.Frequency) * 100; known |= e.at != 0; load = Math.Max(load, use); e = (t, now, use > .5);
        }
        load = Math.Clamp(load, 0, 100); byte* s = stackalloc byte[64]; new Span<byte>(s, 64).Clear(); if (Ask(card.Handle, State, s, 64) && *(uint*)(s + 56) is > 0 and < 1500 and var tenths) heat = tenths / 10.0; return known;
    }
    static bool Ask(uint h, int what, void* to, uint size) { var q = new Query { Handle = h, Type = what, Data = to, Size = size }; return D3DKMTQueryAdapterInfo(&q) == 0; }
    static bool Statistics(int what, int which, byte* b) { new Span<byte>(b, Room).Clear(); *(int*)b = what; *(Luid*)(b + 4) = card.Id; *(int*)(b + Which) = which; return D3DKMTQueryStatistics(b) == 0; }
}
