using System.Collections.Concurrent;
using System.Numerics;

namespace Aftercore;

// Addresses are comparison keys only. All native access uses the current callback or object table.
internal readonly record struct VisibilitySample(nint Actor, uint Entity, bool Shown) {
    public bool ReappearedAfter(VisibilitySample previous) =>
        Shown && Entity is not (0 or 0xE0000000) && previous == this with { Shown = false };
}

internal readonly record struct ShadowOwner(nint Actor, uint Entity, nint Draw, nint Skeleton);

// Publish the range and its reference point together. Worker callbacks never read a partially updated vector.
internal sealed record PhysicsLimit(float Range, Vector3 Center, nint Owner, nint Posed) {
    public bool Rests(nint module, Vector3 position) => Range < 0 ||
        (Range == 0 ? Owner != 0 && module != Owner && module != Posed : Vector3.DistanceSquared(position, Center) > Range * Range);
}

// A new instance isolates callbacks from a previous scene even if a worker finishes late.
internal sealed class PhysicsRest {
    private readonly ConcurrentDictionary<nint, nint> sleeping = new();
    private volatile PhysicsLimit? limit;
    private int skipped;
    public PhysicsLimit? Limit => limit;

    public void Set(float range, Vector3 center, nint owner, nint posed) {
        var old = limit;
        if(old == null || old.Range != range || old.Center != center || old.Owner != owner || old.Posed != posed)
            limit = new(range, center, owner, posed);
    }

    public void Resume() => limit = null;
    public int TakeSkipped() => Interlocked.Exchange(ref skipped, 0);

    public void Sleep(nint module, nint skeleton) {
        Interlocked.Increment(ref skipped);
        if(!sleeping.TryGetValue(module, out var previous) || previous != skeleton)
            sleeping[module] = skeleton;
    }

    public bool Wake(nint module, nint skeleton) =>
        sleeping.ContainsKey(module) && sleeping.TryRemove(module, out var previous) && skeleton != 0 && previous == skeleton;
}
