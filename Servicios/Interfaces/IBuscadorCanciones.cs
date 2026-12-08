namespace SecretParty.Servicios
{
    // INTERFAZ = un contrato: dice QUÉ se puede hacer, pero no CÓMO.
    // EventosController pide un IBuscadorCanciones y no sabe (ni le importa) que por dentro
    // se usa iTunes y una caché. Mañana podríamos cambiar iTunes por Spotify creando otra clase
    // que cumpla este mismo contrato, sin tocar el controlador. (SOLID: la D, inversión de dependencias)
    public interface IBuscadorCanciones
    {
        Task<List<Cancion>> Buscar(string texto);
    }
}
