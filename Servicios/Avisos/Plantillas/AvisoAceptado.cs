namespace SecretParty.Servicios
{
    // Al INVITADO: lo aceptaron. Aquí SÍ va la dirección, porque ya tiene permiso de verla.
    // Lleva el botón de Google Calendar y el .ics adjunto (Calendario = el evento).
    public class AvisoAceptado : IPlantillaAviso
    {
        public TipoAviso Tipo => TipoAviso.Aceptado;

        public ContenidoAviso Armar(DatosAviso d)
        {
            var e = d.Evento!;
            return new(
                Asunto: $"✅ ¡Estás dentro de «{e.Titulo}»!",
                Titulo: "¡Te aceptaron! 🎉",
                Parrafos: new[]
                {
                    $"Ya eres parte de «{e.Titulo}».",
                    $"Cuándo: {Fechas.Larga(e.FechaHora)}",
                    $"Dónde: {e.Direccion} ({e.Zona})",
                    "Es un secret party: no compartas la dirección 🤫"
                },
                TextoBoton: "Ver el hang",
                RutaBoton: $"/Eventos/Detalle/{e.Id}",
                Calendario: e);
        }
    }
}
