namespace Aftercore;

public enum CharacterShadows { Game, Nobody, NearOnly }

/// <summary>What to change. Null (or Game) leaves that part to the game.</summary>
/// <param name="PhysicsRange">Hair and cloth physics only this near, or <see cref="OnlyMe"/>, or <see cref="Nobody"/>.</param>
/// <param name="Visible">At most this many characters.</param>
/// <param name="Effects">In a house, only this many of the nearest furniture effects.</param>
/// <param name="NoNamePlates">Only for the test, to see what they cost.</param>
public readonly record struct Overrides(
    int? Cascades = null, float? Distance = null, int? Lights = null,
    CharacterShadows Characters = CharacterShadows.Game, float NearRange = 15f, float? PhysicsRange = null, int? Visible = null, int? Effects = null, bool NoNamePlates = false) {
    public const float OnlyMe = 0, Nobody = -1;
    // (naming one: without any, C# skips the defaults above)
    public static readonly Overrides None = new(Cascades: null);

    /// <summary>Both at once: the lower of every value.</summary>
    public static Overrides Strictest(in Overrides a, in Overrides b) => new(
        Lower(a.Cascades, b.Cascades), Lower(a.Distance, b.Distance), Lower(a.Lights, b.Lights),
        a.Characters != CharacterShadows.Game ? a.Characters : b.Characters, a.NearRange,
        Lower(a.PhysicsRange, b.PhysicsRange), Lower(a.Visible, b.Visible), Lower(a.Effects, b.Effects));

    private static T? Lower<T>(T? a, T? b) where T : struct, IComparable<T> =>
        a is { } x && b is { } y ? x.CompareTo(y) < 0 ? x : y : a ?? b;
}

/// <summary>A value of the game's that's held at another one. A change the game makes meanwhile is what gets put back.</summary>
public struct Held<T> where T : unmanaged, IEquatable<T> {
    private T game, written;
    private bool holding;

    public bool Holding => holding;

    /// <summary>What the game itself wants there.</summary>
    public T Own(T field) => holding && field.Equals(written) ? game : field;

    public void Set(ref T field, T? wanted) {
        if(!holding && wanted == null) return;
        if(!holding || !field.Equals(written)) game = field;
        holding = wanted != null;
        written = wanted ?? game;
        field = written;
    }
}
