namespace SecretParty.Servicios
{
    // Al ANFITRIÓN: alguien se unió a su hang público
    public class AvisoNuevoInvitado : IPlantillaAviso
    {
        public TipoAviso Tipo => TipoAviso.NuevoInvitado;

        public ContenidoAviso Armar(DatosAviso d)
        {
            var e = d.Evento!;
            var invitado = d.Otro!;
            return new(
                Asunto: $"🎉 {invitado.NombreUsuario} se unió a «{e.Titulo}»",
                Titulo: $"{invitado.NombreUsuario} se apuntó a tu hang",
                Parrafos: new[] { $"Ya está en la lista de «{e.Titulo}» ({Fechas.Larga(e.FechaHora)})." },
                TextoBoton: "Ver quiénes van",
                RutaBoton: $"/Eventos/Detalle/{e.Id}");
        }
    }
}
