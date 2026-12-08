using SecretParty.Models;

namespace SecretParty.Servicios
{
    // Contrato para anotar trazas (paper de patrones).
    // Hoy se guardan en la tabla Trazas de SQLite; con otra clase podrían ir a un archivo o a Jaeger,
    // y nadie más tendría que cambiar.
    public interface IRastreador
    {
        Task RegistrarAsync(string operacion, string servicio, ResultadoTraza resultado,
                            string? detalle = null, long duracionMs = 0);

        Task<T> MedirAsync<T>(string operacion, string servicio, Func<Task<T>> accion);
    }
}
