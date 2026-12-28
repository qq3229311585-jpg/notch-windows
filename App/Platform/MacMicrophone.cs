using System.Runtime.InteropServices;
using Notch.Core;

namespace Notch.Platform;

public sealed unsafe partial class MacMicrophone : Microphone
{
    private const string Audio = "/System/Library/Frameworks/AudioToolbox.framework/AudioToolbox";

    [StructLayout(LayoutKind.Sequential)]
    private struct Format
    {
        public double Rate;
        public uint Id, Flags, BytesPerPacket, FramesPerPacket, BytesPerFrame, Channels, Bits, Reserved;
    }
    [StructLayout(LayoutKind.Sequential)] private struct Block { public uint Capacity; public byte* Data; public uint Size; }

    [LibraryImport(Audio)] private static partial int AudioQueueNewInput(
        Format* format, delegate* unmanaged<nint, nint, Block*, nint, uint, nint, void> handler, nint data, nint loop, nint mode, uint flags, out nint queue);
    [LibraryImport(Audio)] private static partial int AudioQueueAllocateBuffer(nint queue, uint size, out Block* block);
    [LibraryImport(Audio)] private static partial int AudioQueueEnqueueBuffer(nint queue, Block* block, uint count, nint packets);
    [LibraryImport(Audio)] private static partial int AudioQueueStart(nint queue, nint time);
    [LibraryImport(Audio)] private static partial int AudioQueueStop(nint queue, byte now);
    [LibraryImport(Audio)] private static partial int AudioQueueDispose(nint queue, byte now);

    private readonly GCHandle self;
    private nint queue;

    public MacMicrophone() => self = GCHandle.Alloc(this);

    protected override void Open()
    {
        Shut();
        // 'lpcm'，带符号、紧挨着放。
        var format = new Format
        {
            Rate = Sound.Rate, Id = 0x6C70636D, Flags = 4 | 8, BytesPerPacket = 2, FramesPerPacket = 1, BytesPerFrame = 2, Channels = 1, Bits = 16,
        };
        Check(AudioQueueNewInput(&format, &OnSound, GCHandle.ToIntPtr(self), 0, 0, 0, out queue));
        for (var i = 0; i < 4; i++)
        {
            Check(AudioQueueAllocateBuffer(queue, Sound.Rate / 20 * 2, out var block));
            Check(AudioQueueEnqueueBuffer(queue, block, 0, 0));
        }
        Check(AudioQueueStart(queue, 0));
    }

    private void Check(int status)
    {
        if (status == 0) return;
        Shut();
        throw new IOException($"麦克风打不开（{status}）");
    }

    [UnmanagedCallersOnly]
    private static void OnSound(nint data, nint queue, Block* block, nint time, uint count, nint packets)
    {
        if (GCHandle.FromIntPtr(data).Target is not MacMicrophone me) return;
        me.Take(new(block->Data, (int)block->Size));
        _ = AudioQueueEnqueueBuffer(queue, block, 0, 0);
    }

    protected override void Shut()
    {
        if (queue == 0) return;
        var old = queue;
        queue = 0;
        // 等手上这段收完才返回，之后不会再来声音。
        _ = AudioQueueStop(old, 1);
        _ = AudioQueueDispose(old, 1);
    }

    public override void Dispose()
    {
        base.Dispose();
        if (self.IsAllocated) self.Free();
    }
}
