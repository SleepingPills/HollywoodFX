namespace HollywoodFX.Helpers;

/// <summary>
/// Managed counterpart of <c>Comfort.Common.Singleton</c> for types declared in this mod. The game's generic can't be
/// instantiated with a type that IL2CPP doesn't know about. Use the game's own singleton for game types.
/// </summary>
internal static class HfxSingleton<T> where T : class
{
    public static T Instance { get; private set; }

    public static bool Instantiated => Instance != null;

    public static void Create(T instance)
    {
        Instance = instance;
    }

    // Clears the slot unconditionally, the same way the game's singleton does. The argument is only there for parity.
    public static void Release(T instance)
    {
        Instance = null;
    }
}
