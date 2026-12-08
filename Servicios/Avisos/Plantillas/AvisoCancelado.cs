namespace SecretParty.Servicios
{
    // A los INVITADOS: el anfitrión canceló
    public class AvisoCancelado : IPlantillaAviso
    {
        public TipoAviso Tipo => TipoAviso.Cancelado;

        public ContenidoAviso Armar(DatosAviso d)
        {
            var e = d.Evento!;
            return new(
                Asunto: $"😢 Se canceló «{e.Titulo}»",
                Titulo: "Este hang se canceló",
                Parrafos: new[] { $"El anfitrión canceló «{e.Titulo}», que era el {Fechas.Larga(e.FechaHora)}.", "¡Hay más hangs esperándote!" },
                TextoBoton: "Buscar otros hangs",
                RutaBoton: "/Eventos");
        }
    }
}
