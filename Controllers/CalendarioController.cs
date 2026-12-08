using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using SecretParty.Data;
using SecretParty.Models;
using SecretParty.Servicios;

namespace SecretParty.Controllers
{
    // "Mi calendario": los hangs que organizo y a los que me aceptaron, mes por mes.
    [Authorize]
    public class CalendarioController : Controller
    {
        private readonly AppDbContext _db;
        private readonly IResiliencia _resiliencia;

        public CalendarioController(AppDbContext db, IResiliencia resiliencia)
        {
            _db = db;
            _resiliencia = resiliencia;
        }

        private int MiId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

        public override void OnActionExecuting(ActionExecutingContext context)
        {
            if (User.IsInRole("Admin"))
                context.Result = RedirectToAction("Index", "Admin");
        }

        // GET: /Calendario?anio=2026&mes=12   (sin parámetros = el mes actual)
        public async Task<IActionResult> Index(int? anio, int? mes)
        {
            var hoy = Fechas.Ahora.Date;
            var model = new CalendarioViewModel
            {
                Anio = anio ?? hoy.Year,
                Mes = mes is >= 1 and <= 12 ? mes.Value : hoy.Month,
                Hoy = hoy
            };
            if (model.Anio < 2000 || model.Anio > 2100) model.Anio = hoy.Year;

            // Traemos los eventos de TODA la cuadrícula (incluye los días grises del mes anterior/siguiente)
            var desde = model.InicioCuadricula;
            var hasta = desde.AddDays(model.Semanas * 7);
            var yo = MiId;

            var organizo = await _db.Eventos
                .Where(e => e.AnfitrionId == yo && e.FechaHora >= desde && e.FechaHora < hasta)
                .Select(e => new EventoCalendario { Evento = e, Rol = RolEnEvento.Organizo })
                .ToListAsync();

            // A los que pedí entrar: aceptada = "voy", pendiente = "pendiente". Los ocultos por el admin no salen.
            var invitada = await _db.Solicitudes
                .Where(s => s.UsuarioId == yo
                         && s.Estado != EstadoSolicitud.Rechazada
                         && s.Evento!.Estado != EstadoEvento.Oculto
                         && s.Evento.FechaHora >= desde && s.Evento.FechaHora < hasta)
                .Select(s => new EventoCalendario
                {
                    Evento = s.Evento!,
                    Rol = s.Estado == EstadoSolicitud.Aceptada ? RolEnEvento.Voy : RolEnEvento.Pendiente
                })
                .ToListAsync();

            model.Eventos = organizo.Concat(invitada).OrderBy(e => e.Evento.FechaHora).ToList();
            return View(model);
        }

        // GET: /Calendario/Ics/5
        // Descarga un archivo .ics: el formato estándar que entienden Google Calendar,
        // el calendario del iPhone, Outlook... Al abrirlo, el hang se agrega a tu calendario.
        public async Task<IActionResult> Ics(int id)
        {
            var yo = MiId;
            var evento = await _db.Eventos.FindAsync(id);
            if (evento == null) return NotFound();

            // Solo el anfitrión o un invitado ACEPTADO (el archivo trae la dirección secreta)
            var puede = evento.AnfitrionId == yo
                || await _db.Solicitudes.AnyAsync(s => s.EventoId == id && s.UsuarioId == yo && s.Estado == EstadoSolicitud.Aceptada);
            if (!puede) return NotFound();

            var url = Url.Action("Detalle", "Eventos", new { id }, Request.Scheme);

            // El archivo lo arma Servicios/Agenda.cs (lo mismo se adjunta en los correos)
            var bytes = Agenda.ArchivoIcs(evento, url!);
            return File(bytes, "text/calendar", $"secret-party-{evento.Id}.ics");
        }

                // GET: /Calendario/Google/5
        // Abre Google Calendar con el hang ya llenado.
        // FALLBACK: si Google "no responde" (modo caos), plan B = bajar el archivo .ics
        public async Task<IActionResult> Google(int id)
        {
            var yo = MiId;
            var evento = await _db.Eventos.FindAsync(id);
            if (evento == null) return NotFound();

            // Solo el anfitrión o un invitado ACEPTADO (el link trae la dirección secreta)
            var puede = evento.AnfitrionId == yo
                || await _db.Solicitudes.AnyAsync(s => s.EventoId == id && s.UsuarioId == yo && s.Estado == EstadoSolicitud.Aceptada);
            if (!puede) return NotFound();

            var urlDetalle = Url.Action("Detalle", "Eventos", new { id }, Request.Scheme)!;

            var link = await _resiliencia.EjecutarAsync<string?>("AgregarCalendario",
                "GoogleCalendar", () => Task.FromResult<string?>(Agenda.LinkGoogle(evento, urlDetalle)),
                "ArchivoIcs", () => Task.FromResult<string?>(null));

            // Si hay link, vamos a Google; si no, plan B: descargar el .ics
            return link != null ? Redirect(link) : RedirectToAction(nameof(Ics), new { id });
        }
    }
}
