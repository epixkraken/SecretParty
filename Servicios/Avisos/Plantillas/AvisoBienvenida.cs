namespace SecretParty.Servicios
{
    // Al crear la cuenta
    public class AvisoBienvenida : IPlantillaAviso
    {
        public TipoAviso Tipo => TipoAviso.Bienvenida;

        public ContenidoAviso Armar(DatosAviso d) => new(
            Asunto: "🍸 Bienvenida a Secret Party",
            Titulo: "¡Ya eres parte de Secret Party!",
            Parrafos: new[]
            {
                "Aquí encuentras hangs cerca de ti: fiestas, cenas, karaokes y planes secretos.",
                "En los públicos entras al instante. En los privados, el anfitrión te acepta y recién ahí ves la dirección.",
                "Te vamos a avisar por aquí cuando te acepten en un hang y un día antes de cada fiesta."
            },
            TextoBoton: "Buscar hangs",
            RutaBoton: "/Eventos");
    }
}
