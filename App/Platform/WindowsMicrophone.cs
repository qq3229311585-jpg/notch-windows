using System.Runtime.InteropServices;
using Notch.Core;

namespace Notch.Platform;

public sealed unsafe partial class WindowsMicrophone : Microphone
{
    private const int BlockSize = Sound.Rate / 20 * 2, Blocks = 4, Done = 1;

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct Format { public ushort Tag, Channels; public uint Rate, BytesPerSecond; public ushort BytesPerFrame, Bits, Extra; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Header { public byte* Data; public uint Size, Recorded; public nint User; public uint Flags, Loops; public nint Next, Reserved; }

    [LibraryImport("winmm")] private static partial int waveInOpen(out nint device, uint id, Format* format, nint callback, nint data, uint flags);
    [LibraryImport("winmm")] private static partial int waveInPrepareHeader(nint device, Header* header, int size);
    [LibraryImport("winmm")] private static partial int waveInUnprepareHeader(nint device, Header* header, int size);
    [LibraryImport("winmm")] private static partial int waveInAddBuffer(nint device, Header* header, int size);
    [LibraryImport("winmm")] private static partial int waveInStart(nint device);
    [LibraryImport("winmm")] private static partial int waveInReset(nint device);
    [LibraryImport("winmm")] private static partial int waveInClose(nint device);

    private nint device;
    private Header* headers;
    private Thread? reader;
    private volatile bool isStopping;
    private int next;

    protected override void Open()
    {
        Shut();
        var format = new Format { Tag = 1, Channels = 1, Rate = Sound.Rate, BytesPerSecond = Sound.Rate * 2, BytesPerFrame = 2, Bits = 16 };
        // 用系统里选的那个麦克风，采样率不对它会自己转。
        var status = waveInOpen(out device, uint.MaxValue, &format, 0, 0, 0);
        if (status != 0) { device = 0; throw new IOException($"麦克风打不开（{status}）"); }
        headers = (Header*)NativeMemory.AllocZeroed((nuint)(Blocks * (sizeof(Header) + BlockSize)));
        var sound = (byte*)(headers + Blocks);
        for (var i = 0; i < Blocks; i++)
        {
            headers[i].Data = sound + i * BlockSize;
            headers[i].Size = BlockSize;
            Check(waveInPrepareHeader(device, headers + i, sizeof(Header)));
            Check(waveInAddBuffer(device, headers + i, sizeof(Header)));
        }
        Check(waveInStart(device));
        next = 0;
        isStopping = false;
        reader = new Thread(Read) { IsBackground = true, Name = "麦克风" };
        reader.Start();
    }

    private void Check(int status)
    {
        if (status == 0) return;
        Shut();
        throw new IOException($"麦克风打不开（{status}）");
    }

    /// 几块轮着用，录满一块收一块。
    private void Read()
    {
        for (; !isStopping; Thread.Sleep(10))
            while (!isStopping && (Volatile.Read(ref headers[next].Flags) & Done) != 0)
            {
                var full = headers + next;
                Take(new(full->Data, (int)full->Recorded));
                full->Recorded = 0;
                full->Flags &= ~(uint)Done;
                _ = waveInAddBuffer(device, full, sizeof(Header));
                next = (next + 1) % Blocks;
            }
    }

    protected override void Shut()
    {
        if (device == 0) return;
        // 先让读的那边停手，再把没录满的要回来，不然会有一块还挂在系统那里。
        isStopping = true;
        reader?.Join();
        reader = null;
        _ = waveInReset(device);
        for (var i = 0; i < Blocks; i++)
        {
            var rest = headers + (next + i) % Blocks;
            Take(new(rest->Data, (int)rest->Recorded));
        }
        for (var i = 0; i < Blocks; i++) _ = waveInUnprepareHeader(device, headers + i, sizeof(Header));
        _ = waveInClose(device);
        NativeMemory.Free(headers);
        headers = null;
        device = 0;
    }
}
