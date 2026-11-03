namespace DualSenseTool.Core;

/// <summary>
/// Fichas de juegos investigadas: perfiles listos para agregar con un clic desde la app.
/// Cada ficha explica en <see cref="Profile.Notes"/> que esta confirmado y que es ajuste propio.
/// Para sumar un juego: agregar un metodo que devuelva el <see cref="Profile"/> y listarlo en
/// <see cref="Entries"/> (ver CONTRIBUTING en el README).
/// </summary>
public static class GameCatalog
{
    public static IReadOnlyList<Func<Profile>> Entries { get; } = Array.Empty<Func<Profile>>();
}
