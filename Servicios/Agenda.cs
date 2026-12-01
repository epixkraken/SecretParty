using System.Text;
using SecretParty.Models;

namespace SecretParty.Servicios
{
    // Todo lo de "agregar el hang a tu calendario", en un solo lugar.
    // Lo usan CalendarioController (botones de la página) y Avisos (los correos).
    public static class Agenda
    {
        // Cuánto dura un hang en el calendario si no se sabe (los hangs no tienen hora de fin)
        public static readonly TimeSpan Duracion = TimeSpan.FromHours(4);

        // Link que abre Google Calendar con el evento ya llenado (la persona solo toca "Guardar")
        public static string LinkGoogle(Evento e, string urlDetalle)
        {
            var datos = new Dictionary<string, string>
            {
                ["action"] = "TEMPLATE",
                ["text"] = e.Titulo,
                ["dates"] = $"{AUtc(e.FechaHora)}/{AUtc(e.FechaHora + Duracion)}",
                ["details"] = $"{e.Descripcion}\n\n{urlDetalle}",
                ["location"] = $"{e.Direccion} ({e.Zona})"
            };
            // Uri.EscapeDataString convierte espacios, tildes, etc. en %20, %C3%A1... para que viajen bien en la URL
            return "https://calendar.google.com/calendar/render?" +
                   string.Join("&", datos.Select(d => $"{d.Key}={Uri.EscapeDataString(d.Value)}"));
        }

        // Archivo .ics: el formato estándar que entienden Google Calendar, el iPhone, Outlook...
        // Es texto plano con líneas CLAVE:valor.
        public static byte[] ArchivoIcs(Evento e, string urlDetalle)
        {
            var ics = new StringBuilder();
            ics.AppendLine("BEGIN:VCALENDAR");
            ics.AppendLine("VERSION:2.0");
            ics.AppendLine("PRODID:-//Secret Party//ES");
            ics.AppendLine("METHOD:PUBLISH");
            ics.AppendLine("BEGIN:VEVENT");
            ics.AppendLine($"UID:evento-{e.Id}@secretparty");
            ics.AppendLine($"DTSTAMP:{AUtc(Fechas.Ahora)}");
            ics.AppendLine($"DTSTART:{AUtc(e.FechaHora)}");
            ics.AppendLine($"DTEND:{AUtc(e.FechaHora + Duracion)}");
            ics.AppendLine($"SUMMARY:{Escapar(e.Titulo)}");
            ics.AppendLine($"LOCATION:{Escapar(e.Direccion + " (" + e.Zona + ")")}");
            ics.AppendLine($"DESCRIPTION:{Escapar((e.Descripcion ?? "") + "\n\n" + urlDetalle)}");
            ics.AppendLine($"URL:{urlDetalle}");
            ics.AppendLine("BEGIN:VALARM");             // recordatorio 2 horas antes
            ics.AppendLine("TRIGGER:-PT2H");
            ics.AppendLine("ACTION:DISPLAY");
            ics.AppendLine($"DESCRIPTION:{Escapar(e.Titulo)}");
            ics.AppendLine("END:VALARM");
            ics.AppendLine("END:VEVENT");
            ics.AppendLine("END:VCALENDAR");

            // El estándar pide saltos de línea \r\n
            return Encoding.UTF8.GetBytes(ics.ToString().Replace("\r\n", "\n").Replace("\n", "\r\n"));
        }

        // Ecuador es UTC-5 todo el año (no tiene horario de verano), así que sumamos 5 horas
        // y escribimos la hora en UTC con una "Z" al final: 20261206T020000Z
        private static string AUtc(DateTime horaEcuador) =>
            horaEcuador.AddHours(5).ToString("yyyyMMdd'T'HHmmss'Z'");

        // En .ics, las comas, punto y coma y saltos de línea llevan "\" delante
        private static string Escapar(string texto) =>
            texto.Replace("\\", "\\\\").Replace(";", "\\;").Replace(",", "\\,").Replace("\r", "").Replace("\n", "\\n");
    }
}
