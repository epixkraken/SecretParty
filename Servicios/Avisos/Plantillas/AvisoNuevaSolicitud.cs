namespace SecretParty.Servicios
{
    // Al ANFITRIÓN: alguien pidió entrar a su hang privado
    public class AvisoNuevaSolicitud : IPlantillaAviso
    {
        public TipoAviso Tipo => TipoAviso.NuevaSolicitud;

        public ContenidoAviso Armar(DatosAviso d)
        {
            var e = d.Evento!;
            var invitado = d.Otro!;
            return new(
                Asunto: $"💌 {invitado.NombreUsuario} quiere ir a «{e.Titulo}»",
                Titulo: $"{invitado.NombreUsuario} quiere ir a tu hang",
                Parrafos: new[]
                {
                    $"Pidió entrar a «{e.Titulo}» ({Fechas.Larga(e.FechaHora)}).",
                    string.IsNullOrEmpty(d.Mensaje) ? "" : $"Te escribió: “{d.Mensaje}”"
                },
                TextoBoton: "Ver solicitudes",
                RutaBoton: "/Eventos/Solicitudes");
        }
    }
}
