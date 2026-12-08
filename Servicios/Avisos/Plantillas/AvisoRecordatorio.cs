namespace SecretParty.Servicios
{
    // A TODOS (anfitrión y aceptados), un día antes: "no te olvides"
    public class AvisoRecordatorio : IPlantillaAviso
    {
        public TipoAviso Tipo => TipoAviso.Recordatorio;

        public ContenidoAviso Armar(DatosAviso d)
        {
            var e = d.Evento!;
            return new(
                Asunto: $"⏰ No te olvides: «{e.Titulo}» es mañana",
                Titulo: d.EsAnfitrion ? "Tu hang es mañana ✨" : "¡No te olvides de tu fiesta! 🪩",
                Parrafos: new[]
                {
                    d.EsAnfitrion ? $"«{e.Titulo}» está a la vuelta de la esquina." : $"Te esperan en «{e.Titulo}».",
                    $"Cuándo: {Fechas.Larga(e.FechaHora)}",
                    $"Dónde: {e.Direccion} ({e.Zona})"
                },
                TextoBoton: "Ver el hang",
                RutaBoton: $"/Eventos/Detalle/{e.Id}",
                Calendario: e);
        }
    }
}
