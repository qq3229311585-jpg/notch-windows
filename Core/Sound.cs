using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace Notch.Core;

/// 录下来的声音：16000 赫兹、单声道、16 位。
public static class Sound
{
    public const int Rate = 16000;
    public static TimeSpan Length(byte[] pcm) => TimeSpan.FromSeconds(pcm.Length / 2.0 / Rate);

    /// 音量，0 是没声音，1 是很大声。人平常说话大约在中间。
    public static double Level(ReadOnlySpan<byte> pcm) => Math.Clamp((Decibels(pcm) + 55) / 40, 0, 1);

    /// 把音量变成 0 到 1 的起伏：跟这个人刚才最响的时候比，大嗓门小嗓门都看得出一大一小。
    public sealed class Beat
    {
        private const double Range = 0.4;
        private double peak = 0.35, shown;

        public double Next(double level, double seconds)
        {
            // 最响记得久一点，慢慢忘。太安静就不算在说话。
            peak = Math.Max(level, peak - (peak - 0.35) * Math.Min(1, seconds * 0.5));
            var target = level < 0.1 ? 0 : Math.Clamp((level - peak + Range) / Range, 0, 1);
            target *= target;
            shown += (target - shown) * Math.Min(1, seconds * (target > shown ? 26 : 13));
            return shown;
        }
    }

    /// 一点数据都没有，多半是没给麦克风权限。
    public static bool IsDead(byte[] pcm) => pcm.AsSpan().IndexOfAnyExcept((byte)0) < 0;

    /// 从头到尾没人说话。静音发出去会被硬听成「嗯」。
    public static bool IsQuiet(byte[] pcm)
    {
        const int step = Rate / 10 * 2;
        for (var i = 0; i + step <= pcm.Length; i += step)
            if (Decibels(pcm.AsSpan(i, step)) > -50) return false;
        return true;
    }

    private static double Decibels(ReadOnlySpan<byte> pcm)
    {
        var samples = MemoryMarshal.Cast<byte, short>(pcm);
        if (samples.Length == 0) return -100;
        double sum = 0;
        foreach (var s in samples) sum += (double)s * s;
        return 10 * Math.Log10(sum / samples.Length / (32768.0 * 32768) + 1e-10);
    }

    public static byte[] Wav(byte[] pcm)
    {
        var wav = new byte[44 + pcm.Length];
        "RIFF"u8.CopyTo(wav);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(4), 36 + pcm.Length);
        "WAVEfmt "u8.CopyTo(wav.AsSpan(8));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(16), 16);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(20), 1);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(22), 1);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(24), Rate);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(28), Rate * 2);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(32), 2);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(34), 16);
        "data"u8.CopyTo(wav.AsSpan(36));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(40), pcm.Length);
        pcm.CopyTo(wav, 44);
        return wav;
    }
}
