using SecretParty.Models;

namespace SecretParty.Servicios
{
    // Los tipos de correo que existen. Cada uno tiene SU clase en Servicios/Avisos/Plantillas/.
    public enum TipoAviso
    {
        Bienvenida,
        NuevaSolicitud,
        NuevoInvitado,
        Aceptado,
        Cancelado,
        Recordatorio
    }

    // Lo que necesita una plantilla para armar su correo. Cada plantilla usa solo lo que le sirve.
    public record DatosAviso(
        Usuario Para,                 // a quién le llega
        Evento? Evento = null,        // de qué hang se trata
        Usuario? Otro = null,         // la otra persona (ej. quién pidió entrar)
        string? Mensaje = null,       // lo que escribió esa persona
        bool EsAnfitrion = false);    // para el recordatorio: ¿le llega al anfitrión o a un invitado?

    // Lo que devuelve una plantilla: el CONTENIDO del correo, sin HTML.
    // El diseño (colores, botones, HTML) lo pone Avisos, igual para todos los correos.
    public record ContenidoAviso(
        string Asunto,
        string Titulo,
        IEnumerable<string> Parrafos,
        string TextoBoton,
        string RutaBoton,             // ruta dentro de la página, ej. "/Eventos/Detalle/5"
        Evento? Calendario = null);   // si viene, el correo lleva botón de Google Calendar y el .ics

    // EL CONTRATO DE UNA PLANTILLA (patrón Strategy):
    // todas las plantillas se usan igual —Armar(datos)— aunque cada una arme un correo distinto.
    //
    // OPEN/CLOSED: para agregar un correo nuevo se crea OTRA clase que cumpla este contrato
    // (y su valor en TipoAviso). No se toca ninguna plantilla que ya funciona, ni la fábrica, ni Avisos.
    public interface IPlantillaAviso
    {
        TipoAviso Tipo { get; }
        ContenidoAviso Armar(DatosAviso datos);
    }
}
