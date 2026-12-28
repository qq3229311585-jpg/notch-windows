namespace Notch.Core;

/// 弹簧：时长 d 定快慢，弹性 b 定弹不弹。换目标时带着现在的位置和速度接着走。
public sealed class Spring(double value)
{
    /// 差这么点、慢成这样就算停了。
    private const double Near = 0.4, Slow = 8;
    private double omega = 2 * Math.PI / 0.45, zeta = 0.85;

    public double Value { get; private set; } = value;
    public double Velocity { get; private set; }
    public double Target { get; private set; } = value;
    public bool IsResting => Value == Target && Velocity == 0;

    public void Aim(double target, double duration, double bounce)
    {
        (Target, omega, zeta) = (target, 2 * Math.PI / duration, Math.Clamp(1 - bounce, 0.05, 1));
    }

    /// 只挪目标，快慢不变。
    public void Follow(double target) => Target = target;

    /// 直接放到这儿。
    public void Snap(double value) => (Value, Target, Velocity) = (value, value, 0);

    /// 别处在算位置时，让它记着走到哪、多快。
    public void Carry(double value, double velocity) => (Value, Velocity) = (value, velocity);

    /// 过了 seconds 秒。照公式算，一帧长短不一也不会跑偏。
    public void Step(double seconds)
    {
        if (IsResting || seconds <= 0) return;
        var x = Value - Target;
        var v = Velocity;
        var decay = Math.Exp(-zeta * omega * seconds);
        if (zeta >= 1)
        {
            var c = v + omega * x;
            (x, v) = ((x + c * seconds) * decay, (v - omega * c * seconds) * decay);
        }
        else
        {
            var fast = omega * Math.Sqrt(1 - zeta * zeta);
            var b = (v + zeta * omega * x) / fast;
            var (sin, cos) = Math.SinCos(fast * seconds);
            (x, v) = (decay * (x * cos + b * sin),
                decay * ((b * fast - zeta * omega * x) * cos - (x * fast + zeta * omega * b) * sin));
        }
        if (Math.Abs(x) < Near && Math.Abs(v) < Slow) Snap(Target);
        else (Value, Velocity) = (Target + x, v);
    }
}
