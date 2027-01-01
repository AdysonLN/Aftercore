using System.Diagnostics;

namespace Aftercore;

/// <summary>What something here costs, in milliseconds a frame, over the last hundred frames or so.</summary>
public sealed class Cost {
    private double average;

    public float Ms => (float)average;
    /// <summary>The single slowest one since <see cref="Forget"/>.</summary>
    public float Slowest { get; private set; }
    public void Forget() => Slowest = 0;

    public void Since(long start) => Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
    public void Add(double ms) {
        average += (ms - average) * 0.02;
        Slowest = MathF.Max(Slowest, (float)ms);
    }
}
