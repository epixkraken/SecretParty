namespace SecretParty.Servicios
{
    // Contrato de "ejecutar algo que puede fallar": reintentar (retry) y, si no, usar un plan B (fallback).
    public interface IResiliencia
    {
        Task<T> EjecutarAsync<T>(
            string operacion,
            string servicio, Func<Task<T>> principal,
            string servicioPlanB, Func<Task<T>> planB,
            int intentos = 3);
    }
}
