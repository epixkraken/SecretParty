using System.Net;
using System.Net.Mail;
using System.Net.Mime;
using System.Text;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using SecretParty.Data;
using SecretParty.Models;

namespace SecretParty.Servicios
{
    // Un archivo pegado al correo (ej. el .ics para agregar el hang al calendario)
    public record Adjunto(string Nombre, byte[] Datos, string Tipo);

    // Un correo listo para mandar. Texto = versión simple; Html = versión bonita (opcional).
    public record Correo(string Para, string Asunto, string Texto, string? Html = null, Adjunto? Adjunto = null);

    // Lo que dice "Correo" en appsettings. La CLAVE nunca va en GitHub:
    // va en appsettings.Secretos.json (está en .gitignore).
    public class ConfigCorreo
    {
        public bool Habilitado { get; set; }
        public string Servidor { get; set; } = "smtp.gmail.com";
        public int Puerto { get; set; } = 587;
        public string Usuario { get; set; } = "";
        public string Clave { get; set; } = "";
        public string Remitente { get; set; } = "";
        public string NombreRemitente { get; set; } = "Secret Party";

        // LISTA DE PERMITIDOS (opcional). Si tiene correos, SOLO a esos se les escribe.
        // Sirve porque los usuarios de prueba tienen correos inventados (mateo@mail.com...):
        // así no le mandamos correos a direcciones que no existen (Gmail se llena de rebotes y
        // puede pensar que somos spam). Vacía = se le escribe a todos.
        public List<string> SoloEnviarA { get; set; } = new();
    }

    // LA COLA DE CORREOS.
    // Mandar un correo tarda 1 o 2 segundos (hay que conectarse a Gmail).
    // Si lo hiciéramos dentro de la petición, la persona que toca "Quiero ir" esperaría.
    // Por eso el controlador solo DEJA el correo en esta cola (es instantáneo) y sigue;
    // otro trabajador en segundo plano (EnviadorCorreos) los saca y los manda.
    // Es Singleton: una sola cola para toda la app.
    public class ColaCorreos
    {
        // Bounded = con tope. Si se llenara (500), descarta el más viejo en vez de llenar la memoria.
        private readonly Channel<Correo> _canal = Channel.CreateBounded<Correo>(
            new BoundedChannelOptions(500) { FullMode = BoundedChannelFullMode.DropOldest });

        public void Encolar(Correo correo) => _canal.Writer.TryWrite(correo);

        public IAsyncEnumerable<Correo> Leer(CancellationToken cancelar) => _canal.Reader.ReadAllAsync(cancelar);
    }

    // EL TRABAJADOR que manda los correos de la cola, uno por uno.
    // BackgroundService = una tarea que ASP.NET arranca junto con la app y corre todo el tiempo.
    public class EnviadorCorreos : BackgroundService
    {
        private readonly ColaCorreos _cola;
        private readonly IServiceScopeFactory _scopes;
        private readonly IConfiguration _config;
        private readonly ILogger<EnviadorCorreos> _log;
        private readonly IWebHostEnvironment _env;

        public EnviadorCorreos(ColaCorreos cola, IServiceScopeFactory scopes, IConfiguration config,
                               ILogger<EnviadorCorreos> log, IWebHostEnvironment env)
        {
            _cola = cola;
            _scopes = scopes;
            _config = config;
            _log = log;
            _env = env;
        }

        protected override async Task ExecuteAsync(CancellationToken cancelar)
        {
            await foreach (var correo in _cola.Leer(cancelar))
            {
                try
                {
                    // Se lee en cada correo: si cambias appsettings.Secretos.json, vale sin reiniciar
                    var cfg = _config.GetSection("Correo").Get<ConfigCorreo>() ?? new ConfigCorreo();

                    // ¿Está en la lista de permitidos? Si no, no se manda (ni se intenta)
                    if (cfg.SoloEnviarA.Count > 0
                        && !cfg.SoloEnviarA.Any(p => string.Equals(p.Trim(), correo.Para.Trim(), StringComparison.OrdinalIgnoreCase)))
                    {
                        _log.LogInformation("Correo a {Para} omitido: no está en Correo:SoloEnviarA", correo.Para);
                        continue;
                    }

                    // Un BackgroundService no tiene "petición", así que creamos un scope propio
                    // para pedir los servicios Scoped (Resiliencia, Rastreador...).
                    using var scope = _scopes.CreateScope();
                    var resiliencia = scope.ServiceProvider.GetRequiredService<IResiliencia>();

                    // RETRY + FALLBACK, igual que el resto de la app:
                    // hasta 3 intentos al servidor de correo; si no, plan B = dejarlo anotado en el log.
                    await resiliencia.EjecutarAsync<bool>("EnviarCorreo",
                        "Correo", async () => { await Mandar(cfg, correo, cancelar); return true; },
                        "CorreoSoloEnLog", () =>
                        {
                            _log.LogWarning("No se pudo mandar el correo a {Para}: {Asunto}", correo.Para, correo.Asunto);
                            return Task.FromResult(false);
                        });
                }
                catch (Exception ex)
                {
                    // Un correo roto NUNCA debe tumbar al trabajador: anotamos y seguimos con el siguiente
                    _log.LogError(ex, "Error con el correo a {Para}", correo.Para);
                }
            }
        }

        private async Task Mandar(ConfigCorreo cfg, Correo correo, CancellationToken cancelar)
        {
            if (!cfg.Habilitado || string.IsNullOrEmpty(cfg.Usuario) || string.IsNullOrEmpty(cfg.Clave))
            {
                // En tu compu, sin configurar: no se manda nada, solo se muestra en la consola
                _log.LogInformation("CORREO (sin enviar, Correo:Habilitado = false)\nPara: {Para}\nAsunto: {Asunto}\n{Texto}{Adjunto}",
                    correo.Para, correo.Asunto, correo.Texto, correo.Adjunto != null ? $"\n[adjunto: {correo.Adjunto.Nombre}]" : "");

                // Solo en tu compu (Development): también lo guardamos como .html en la carpeta
                // correos-de-prueba/, para abrirlo con doble clic y ver cómo queda.
                if (_env.IsDevelopment() && correo.Html != null)
                {
                    var carpeta = Path.Combine(_env.ContentRootPath, "correos-de-prueba");
                    Directory.CreateDirectory(carpeta);
                    var nombre = $"{DateTime.Now:yyyy-MM-dd_HH-mm-ss-fff}_{string.Concat(correo.Para.Split(Path.GetInvalidFileNameChars()))}.html";
                    await File.WriteAllTextAsync(Path.Combine(carpeta, nombre), correo.Html, cancelar);
                }
                return;
            }

            using var cliente = new SmtpClient(cfg.Servidor, cfg.Puerto)
            {
                EnableSsl = true, // STARTTLS: la clave y el correo viajan cifrados
                Credentials = new NetworkCredential(cfg.Usuario, cfg.Clave),
                Timeout = 15000
            };
            using var mensaje = new MailMessage
            {
                From = new MailAddress(string.IsNullOrEmpty(cfg.Remitente) ? cfg.Usuario : cfg.Remitente, cfg.NombreRemitente),
                Subject = correo.Asunto,
                SubjectEncoding = Encoding.UTF8,
                Body = correo.Texto,          // la versión simple, para programas que no muestran HTML
                BodyEncoding = Encoding.UTF8,
                IsBodyHtml = false
            };
            mensaje.To.Add(correo.Para);

            // La versión bonita va como "vista alternativa": Gmail muestra esta, otros programas la simple
            if (correo.Html != null)
                mensaje.AlternateViews.Add(AlternateView.CreateAlternateViewFromString(correo.Html, Encoding.UTF8, MediaTypeNames.Text.Html));

            if (correo.Adjunto != null)
                mensaje.Attachments.Add(new Attachment(new MemoryStream(correo.Adjunto.Datos), correo.Adjunto.Nombre, correo.Adjunto.Tipo));

            await cliente.SendMailAsync(mensaje, cancelar);
        }
    }

    // Arma los correos de cada situación y los deja en la cola.
    // Scoped: lo piden los controladores en el constructor, como AlmacenFotos.
    public class Avisos : IAvisos
    {
        private readonly ColaCorreos _cola;
        private readonly string _urlBase;

        public Avisos(ColaCorreos cola, IConfiguration config)
        {
            _cola = cola;
            // Los correos necesitan links completos (https://...). Fuera de una petición no sabemos el dominio,
            // así que viene de la configuración: App:UrlBase.
            _urlBase = (config["App:UrlBase"] ?? "https://secretparty.runasp.net").TrimEnd('/');
        }

        private string Link(string ruta) => _urlBase + ruta;

        // ---------- las situaciones ----------

        // Al crear la cuenta
        public void Bienvenida(Usuario u) =>
            Mandar(u, "🍸 Bienvenida a Secret Party",
                "¡Ya eres parte de Secret Party!",
                new[]
                {
                    "Aquí encuentras hangs cerca de ti: fiestas, cenas, karaokes y planes secretos.",
                    "En los públicos entras al instante. En los privados, el anfitrión te acepta y recién ahí ves la dirección.",
                    "Te vamos a avisar por aquí cuando te acepten en un hang y un día antes de cada fiesta."
                },
                ("Buscar hangs", Link("/Eventos")));

        // Al ANFITRIÓN: alguien pidió entrar a su hang privado
        public void NuevaSolicitud(Evento e, Usuario anfitrion, Usuario invitado, string? mensaje) =>
            Mandar(anfitrion, $"💌 {invitado.NombreUsuario} quiere ir a «{e.Titulo}»",
                $"{invitado.NombreUsuario} quiere ir a tu hang",
                new[]
                {
                    $"Pidió entrar a «{e.Titulo}» ({Fechas.Larga(e.FechaHora)}).",
                    string.IsNullOrEmpty(mensaje) ? "" : $"Te escribió: “{mensaje}”"
                },
                ("Ver solicitudes", Link("/Eventos/Solicitudes")));

        // Al ANFITRIÓN: alguien se unió a su hang público
        public void NuevoInvitado(Evento e, Usuario anfitrion, Usuario invitado) =>
            Mandar(anfitrion, $"🎉 {invitado.NombreUsuario} se unió a «{e.Titulo}»",
                $"{invitado.NombreUsuario} se apuntó a tu hang",
                new[] { $"Ya está en la lista de «{e.Titulo}» ({Fechas.Larga(e.FechaHora)})." },
                ("Ver quiénes van", Link($"/Eventos/Detalle/{e.Id}")));

        // Al INVITADO: lo aceptaron. Aquí SÍ va la dirección, porque ya tiene permiso de verla.
        // Lleva el botón de Google Calendar y el .ics adjunto.
        public void Aceptado(Evento e, Usuario invitado) =>
            Mandar(invitado, $"✅ ¡Estás dentro de «{e.Titulo}»!",
                "¡Te aceptaron! 🎉",
                new[]
                {
                    $"Ya eres parte de «{e.Titulo}».",
                    $"Cuándo: {Fechas.Larga(e.FechaHora)}",
                    $"Dónde: {e.Direccion} ({e.Zona})",
                    "Es un secret party: no compartas la dirección 🤫"
                },
                ("Ver el hang", Link($"/Eventos/Detalle/{e.Id}")),
                calendario: e);

        // A los INVITADOS: el anfitrión canceló
        public void Cancelado(Evento e, Usuario invitado) =>
            Mandar(invitado, $"😢 Se canceló «{e.Titulo}»",
                "Este hang se canceló",
                new[] { $"El anfitrión canceló «{e.Titulo}», que era el {Fechas.Larga(e.FechaHora)}.", "¡Hay más hangs esperándote!" },
                ("Buscar otros hangs", Link("/Eventos")));

        // A TODOS (anfitrión y aceptados), un día antes: "no te olvides"
        public void Recordatorio(Evento e, Usuario u, bool esAnfitrion) =>
            Mandar(u, $"⏰ No te olvides: «{e.Titulo}» es mañana",
                esAnfitrion ? "Tu hang es mañana ✨" : "¡No te olvides de tu fiesta! 🪩",
                new[]
                {
                    esAnfitrion ? $"«{e.Titulo}» está a la vuelta de la esquina." : $"Te esperan en «{e.Titulo}».",
                    $"Cuándo: {Fechas.Larga(e.FechaHora)}",
                    $"Dónde: {e.Direccion} ({e.Zona})"
                },
                ("Ver el hang", Link($"/Eventos/Detalle/{e.Id}")),
                calendario: e);

        // ---------- cómo se arma cada correo ----------

        private void Mandar(Usuario? para, string asunto, string titulo, IEnumerable<string> parrafos,
                            (string Texto, string Url) boton, Evento? calendario = null)
        {
            if (para == null || string.IsNullOrWhiteSpace(para.Email)) return;
            var lineas = parrafos.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();

            // Si el correo es de un hang, sumamos Google Calendar (botón) y el .ics (adjunto)
            string? google = null;
            Adjunto? adjunto = null;
            if (calendario != null)
            {
                var detalle = Link($"/Eventos/Detalle/{calendario.Id}");
                google = Agenda.LinkGoogle(calendario, detalle);
                adjunto = new Adjunto($"secret-party-{calendario.Id}.ics", Agenda.ArchivoIcs(calendario, detalle), "text/calendar");
            }

            // Versión simple (texto)
            var texto = new StringBuilder($"Hola {para.NombreUsuario},\n\n{titulo}\n\n");
            foreach (var l in lineas) texto.Append(l).Append('\n');
            texto.Append($"\n{boton.Texto}: {boton.Url}\n");
            if (google != null) texto.Append($"Agregar a Google Calendar: {google}\n(o abre el archivo .ics adjunto)\n");
            texto.Append("\n— Secret Party 🍸\nEste correo es automático, no hace falta responder.");

            _cola.Encolar(new Correo(para.Email, Limpio(asunto), texto.ToString(),
                Html(para.NombreUsuario, titulo, lineas, boton, google), adjunto));
        }

        // La versión bonita, con los colores de Secret Party.
        // Los correos no aceptan CSS en archivos aparte: todo va en style="..." dentro de cada etiqueta.
        // SEGURIDAD: todo lo que escribió un usuario (nombre, título del hang, su mensaje) pasa por
        // HtmlEncode, así un título con <script> o HTML raro se ve como texto y no hace nada.
        private static string Html(string nombre, string titulo, List<string> lineas, (string Texto, string Url) boton, string? google)
        {
            static string E(string s) => WebUtility.HtmlEncode(s);
            string Boton(string txt, string url, string fondo) =>
                $"<a href=\"{E(url)}\" style=\"display:inline-block;margin:6px 6px 0 0;padding:12px 26px;border-radius:45px;border:2.5px solid #000000;background:{fondo};color:#120000;font-weight:600;text-decoration:none\">{E(txt)}</a>";

            var html = new StringBuilder();
            html.Append("<!doctype html><html lang=\"es\"><body style=\"margin:0;padding:24px 12px;background:#f4f3f7;font-family:Poppins,Arial,sans-serif;color:#120000\">");
            html.Append("<div style=\"max-width:520px;margin:0 auto\">");
            html.Append("<p style=\"margin:0 0 14px;font-size:22px;font-weight:700\">Secret <span style=\"color:#b9a3fc;font-style:italic\">Party</span> 🍸</p>");
            html.Append("<div style=\"background:#ffffff;border:2.5px solid #000000;border-radius:31px;padding:26px 26px 22px\">");
            html.Append($"<p style=\"margin:0 0 6px;font-size:15px\">Hola {E(nombre)},</p>");
            html.Append($"<h1 style=\"margin:0 0 16px;font-size:24px;line-height:1.25\">{E(titulo)}</h1>");
            foreach (var l in lineas)
                html.Append($"<p style=\"margin:0 0 10px;font-size:15px;line-height:1.5\">{E(l)}</p>");
            html.Append("<div style=\"margin-top:16px\">");
            html.Append(Boton(boton.Texto, boton.Url, "#d6c9fe"));
            if (google != null) html.Append(Boton("📅 Agregar a Google Calendar", google, "#e0feca"));
            html.Append("</div>");
            if (google != null)
                html.Append("<p style=\"margin:14px 0 0;font-size:13px;color:#55484f\">¿Usas iPhone u Outlook? Abre el archivo .ics adjunto.</p>");
            html.Append("</div>");
            html.Append("<p style=\"margin:14px 8px 0;font-size:12px;color:#55484f\">Este correo es automático, no hace falta responder.</p>");
            html.Append("</div></body></html>");
            return html.ToString();
        }

        // El asunto no puede tener saltos de línea (sería una forma de colar cabeceras falsas en el correo)
        private static string Limpio(string t) => t.Replace("\r", " ").Replace("\n", " ").Trim();
    }

    // RECORDATORIOS: cada 10 minutos busca los hangs que empiezan en las próximas 24 horas
    // y que todavía no avisaron, y les manda un correo al anfitrión y a los aceptados.
    public class RecordatorioHangs : BackgroundService
    {
        public static readonly TimeSpan CadaCuanto = TimeSpan.FromMinutes(10);
        public static readonly TimeSpan Anticipacion = TimeSpan.FromHours(24);

        private readonly IServiceScopeFactory _scopes;
        private readonly ILogger<RecordatorioHangs> _log;

        public RecordatorioHangs(IServiceScopeFactory scopes, ILogger<RecordatorioHangs> log)
        {
            _scopes = scopes;
            _log = log;
        }

        protected override async Task ExecuteAsync(CancellationToken cancelar)
        {
            // PeriodicTimer = un reloj que "suena" cada 10 minutos sin bloquear nada
            using var reloj = new PeriodicTimer(CadaCuanto);
            do
            {
                try { await Revisar(cancelar); }
                catch (Exception ex) { _log.LogError(ex, "Falló la revisión de recordatorios"); }
            }
            while (await reloj.WaitForNextTickAsync(cancelar));
        }

        private async Task Revisar(CancellationToken cancelar)
        {
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var avisos = scope.ServiceProvider.GetRequiredService<IAvisos>();
            var ahora = Fechas.Ahora;

            var proximos = await db.Eventos
                .Include(e => e.Anfitrion)
                .Include(e => e.Solicitudes.Where(s => s.Estado == EstadoSolicitud.Aceptada)).ThenInclude(s => s.Usuario)
                .Where(e => !e.RecordatorioEnviado && e.Estado == EstadoEvento.Activo
                         && e.FechaHora > ahora && e.FechaHora <= ahora + Anticipacion)
                .ToListAsync(cancelar);

            foreach (var e in proximos)
            {
                // Primero lo marcamos y guardamos: así, aunque la app se reinicie, nadie recibe el aviso dos veces
                e.RecordatorioEnviado = true;
                await db.SaveChangesAsync(cancelar);

                avisos.Recordatorio(e, e.Anfitrion!, esAnfitrion: true);
                foreach (var s in e.Solicitudes)
                    avisos.Recordatorio(e, s.Usuario!, esAnfitrion: false);
            }
        }
    }
}
