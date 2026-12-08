namespace SecretParty.Servicios
{
    // Contrato del inyector de fallas (Modo caos).
    // La lista de servicios que se pueden romper sigue en Caos.ServiciosDisponibles (es fija, no cambia por objeto).
    public interface ICaos
    {
        bool Activo { get; }
        int Probabilidad(string servicio);
        void Configurar(string servicio, int porcentaje);
        void ApagarTodo();
        void TalVezFallar(string servicio);
    }
}
